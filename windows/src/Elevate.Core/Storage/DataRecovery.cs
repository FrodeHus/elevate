using System.Text.Json;
using System.Text.Json.Nodes;
using Elevate.Core.Models;
using Elevate.Core.Transfer;

namespace Elevate.Core.Storage;

/// <summary>The steps of Reset Elevate, in the order they run. Their ids are the marker's keys.</summary>
public enum ResetStep
{
    StopWork,
    Credentials,
    Notifications,
    Integrations,
    Files,
    Preferences,
    Verify,
}

public enum ResetStepStatus
{
    Pending,
    Done,
    Failed,
}

/// <summary>
/// <c>reset-in-progress.json</c>: written before Reset Elevate deletes anything and removed only
/// once every step is verified, so a crash or quit mid-reset resumes on the next launch. It holds
/// step ids and their status only, never names, credentials or paths.
/// </summary>
public static class ResetMarker
{
    public const string FileName = "reset-in-progress.json";

    public static string Id(ResetStep step) => step switch
    {
        ResetStep.StopWork => "stopWork",
        ResetStep.Credentials => "credentials",
        ResetStep.Notifications => "notifications",
        ResetStep.Integrations => "integrations",
        ResetStep.Files => "files",
        ResetStep.Preferences => "preferences",
        _ => "verify",
    };

    private static string Id(ResetStepStatus status) => status switch
    {
        ResetStepStatus.Done => "done",
        ResetStepStatus.Failed => "failed",
        _ => "pending",
    };

    /// <summary>Every step pending: what a new reset starts from.</summary>
    public static Dictionary<ResetStep, ResetStepStatus> Fresh() =>
        Enum.GetValues<ResetStep>().ToDictionary(s => s, _ => ResetStepStatus.Pending);

    public static byte[] Encode(IReadOnlyDictionary<ResetStep, ResetStepStatus> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var map = new JsonObject();
        foreach (var step in Enum.GetValues<ResetStep>())
        {
            map[Id(step)] = Id(steps.GetValueOrDefault(step));
        }

        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["version"] = 1, ["steps"] = map });
    }

    /// <summary>
    /// The recorded steps. Anything unreadable or missing counts as pending, so a damaged marker
    /// still resumes the whole reset rather than letting the app start on half-deleted data.
    /// </summary>
    public static Dictionary<ResetStep, ResetStepStatus> Decode(byte[] bytes)
    {
        var steps = Fresh();
        try
        {
            if (JsonNode.Parse(bytes)?["steps"] is JsonObject map)
            {
                foreach (var step in Enum.GetValues<ResetStep>())
                {
                    if (map[Id(step)]?.GetValue<string>() == "done")
                    {
                        steps[step] = ResetStepStatus.Done;
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
        }

        return steps;
    }

    /// <summary>The marker in <paramref name="directory"/>, or null when no reset is in progress.</summary>
    public static Dictionary<ResetStep, ResetStepStatus>? Read(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return Decode(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Present but unreadable is still a reset in progress.
            return Fresh();
        }
    }

    public static bool Exists(string directory) => File.Exists(Path.Combine(directory, FileName));

    /// <summary>Writes the marker (temp file plus move). Throws: a reset must not start without it.</summary>
    public static void Write(string directory, IReadOnlyDictionary<ResetStep, ResetStepStatus> steps)
    {
        var path = Path.Combine(directory, FileName);
        File.WriteAllBytes(path + ".tmp", Encode(steps));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static void Remove(string directory) => OwnedFiles.Delete(directory, FileName);
}

/// <summary>The data does not look like Elevate's own (a link, a folder, a device), so it is left in place.</summary>
public sealed class OwnershipException() : IOException("Elevate couldn't confirm it owns some saved data.");

/// <summary>
/// The files Reset Elevate removes from the storage directory, by exact name: never a wildcard,
/// never the directory itself, never anything it cannot confirm is a plain file of its own.
/// </summary>
public static class OwnedFiles
{
    /// <summary>State, its recovery copy, caches, the MSAL token cache and the shell log.</summary>
    public static IReadOnlyList<string> Data { get; } =
    [
        "state.json", "state.json.bak", "state.json.tmp",
        "roles-cache.json", "roles-cache.json.tmp",
        "managed-profiles.json", "managed-profiles.json.tmp",
        // MSAL Extensions' CrossPlatLock names its lock file after the cache and deletes it on
        // close; one left behind by a crash is still ours.
        "msal.cache", "msal.cache.lockfile",
        "elevate.log",
        // An import's rollback copy: token-free, and gone once the import is written.
        ImportJournal.FileName, ImportJournal.FileName + ".tmp",
    ];

    public static IReadOnlyList<string> Preferences { get; } = ["settings.json", "settings.json.tmp"];

    /// <summary>
    /// Deletes one known file. Absent is success. A link, reparse point, folder or device in its
    /// place, or a storage directory that is itself a link, throws <see cref="OwnershipException"/>
    /// and nothing is touched.
    /// </summary>
    public static void Delete(string directory, string name)
    {
        if (Inspect(directory, name) is { } file)
        {
            file.Delete();
        }
    }

    /// <summary>Whether the known file is gone. Something Elevate does not own in its place counts as not gone.</summary>
    public static bool IsGone(string directory, string name)
    {
        try
        {
            return Inspect(directory, name) is null;
        }
        catch (OwnershipException)
        {
            return false;
        }
    }

    private static FileInfo? Inspect(string directory, string name)
    {
        var folder = new DirectoryInfo(directory);
        if (folder.LinkTarget is not null || (folder.Exists && folder.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new OwnershipException();
        }

        var file = new FileInfo(Path.Combine(folder.FullName, name));
        // LinkTarget first: it answers for a dangling link too, which Exists does not see.
        if (file.LinkTarget is not null || Directory.Exists(file.FullName))
        {
            throw new OwnershipException();
        }

        if (!file.Exists)
        {
            return null;
        }

        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Directory)) != 0
            || !string.Equals(file.DirectoryName, folder.FullName.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new OwnershipException();
        }

        return file;
    }
}

/// <summary>
/// What Reset Elevate would remove, as counts only: no names, addresses or ids. Port of the
/// shared package 11 summary; the strings match the macOS app.
/// </summary>
public sealed record ResetInventory(int Accounts, int Tenants, int Profiles, int Favorites, bool Readable, bool HasPolicy)
{
    public const string SignInsGroup = "Saved sign-ins and app registration settings";
    public const string PreferencesGroup = "Preferences, shortcuts, history and cached data";
    public const string UnreadableNote = "Some data is unreadable. Counts are unavailable. Reset also removes local recovery copies.";
    public const string ActiveAccessTitle = "Active access will continue";
    public const string ActiveAccessBody = "Resetting won't end active roles or cancel pending requests. Local expiry alerts will stop.";
    public const string PolicyNote = "Settings your organization manages will still apply.";
    public const string OtherAppsNote = "The command-line tool and other apps keep their own data.";

    /// <summary>
    /// Counts from the saved state. Accounts are distinct identity ids; tenants are account–tenant
    /// pairs, so a tenant tracked under two accounts counts twice. Personal profiles are split by
    /// the sidebar's favorite predicate, one favorite per role; published profiles never reach
    /// the state and are excluded again here in case one did.
    /// </summary>
    public static ResetInventory From(AppState state, Func<ActivationProfile, bool> isFavorite, bool hasPolicy)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(isFavorite);
        var personal = state.Profiles.Where(p => p.Source == ProfileSource.User).ToList();
        return new ResetInventory(
            state.Identities.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count(),
            state.Tenants.Select(t => t.Key).Distinct().Count(),
            personal.Count(p => !isFavorite(p)),
            personal.Where(isFavorite).Select(p => p.Entries[0].RoleKey).Distinct().Count(),
            Readable: true,
            hasPolicy);
    }

    public static ResetInventory Unreadable(bool hasPolicy) => new(0, 0, 0, 0, Readable: false, hasPolicy);

    /// <summary>The "What will be removed" lines; a count group with nothing in it is left out.</summary>
    public IReadOnlyList<string> Groups
    {
        get
        {
            if (!Readable)
            {
                return ["Accounts and tracked tenants", "Personal profiles and favorites", SignInsGroup, PreferencesGroup];
            }

            var groups = new List<string>();
            if (Pair(Count(Accounts, "account"), Count(Tenants, "tracked tenant")) is { } accounts)
            {
                groups.Add(accounts);
            }

            if (Pair(Count(Profiles, "personal profile"), Count(Favorites, "favorite")) is { } profiles)
            {
                groups.Add(profiles);
            }

            groups.Add(SignInsGroup);
            groups.Add(PreferencesGroup);
            return groups;
        }
    }

    /// <summary>The paragraphs under <see cref="ActiveAccessTitle"/>, shown whatever could be read.</summary>
    public IReadOnlyList<string> Warnings =>
        HasPolicy ? [ActiveAccessBody, PolicyNote, OtherAppsNote] : [ActiveAccessBody, OtherAppsNote];

    private static string? Count(int n, string noun) => n == 0 ? null : $"{n} {noun}{(n == 1 ? "" : "s")}";

    private static string? Pair(string? first, string? second) => (first, second) switch
    {
        (null, null) => null,
        (null, _) => second,
        (_, null) => first,
        _ => $"{first} and {second}",
    };
}

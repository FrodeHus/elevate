using System.Text.Json;
using System.Text.Json.Nodes;
using Elevate.Core.Storage;

namespace Elevate.Core.Transfer;

/// <summary>
/// <c>import-journal.json</c>: written before an import touches <c>state.json</c> and
/// <c>settings.json</c>, removed once both are written. It holds the previous <c>state.json</c>
/// bytes (accounts and profiles, never tokens) and the previous notification privacy, so an
/// import that fails or is cut short by a crash is rolled back on the next launch. Lives in the
/// app's own directory and is one of the files Reset Elevate removes.
/// </summary>
public static class ImportJournal
{
    public const string FileName = "import-journal.json";

    /// <summary>Records what to restore. Throws: an import must not start without it.</summary>
    public static void Begin(string directory, bool hideNotificationDetails)
    {
        var state = Path.Combine(directory, "state.json");
        var node = new JsonObject
        {
            ["version"] = 1,
            ["state"] = File.Exists(state) ? Convert.ToBase64String(File.ReadAllBytes(state)) : null,
            ["hideNotificationDetails"] = hideNotificationDetails,
        };
        var path = Path.Combine(directory, FileName);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(node));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The import is complete: nothing to roll back.</summary>
    public static void End(string directory) => OwnedFiles.Delete(directory, FileName);

    /// <summary>
    /// Puts <c>state.json</c> back as it was before the unfinished import and removes the journal.
    /// Returns the notification privacy to restore, or null when there was no journal. A journal
    /// that cannot be read is removed without restoring anything: the atomic state write means the
    /// file is either the old one or the complete new one.
    /// </summary>
    public static bool? Recover(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        bool? hide = null;
        try
        {
            var node = JsonNode.Parse(File.ReadAllBytes(path));
            hide = node?["hideNotificationDetails"]?.GetValue<bool>();
            var state = Path.Combine(directory, "state.json");
            if (node?["state"]?.GetValue<string>() is { } saved)
            {
                var bytes = Convert.FromBase64String(saved);
                // Unchanged when the import's own write is what failed: nothing to put back.
                if (!File.Exists(state) || !File.ReadAllBytes(state).AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(state + ".tmp", bytes);
                    File.Move(state + ".tmp", state, overwrite: true);
                }
            }
            else
            {
                OwnedFiles.Delete(directory, "state.json");
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
        }

        End(directory);
        return hide;
    }
}

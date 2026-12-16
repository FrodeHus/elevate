using Elevate.Core.Models;
using Elevate.Core.Storage;

namespace Elevate.Core.Transfer;

/// <summary>What an export holds, as counts for its page. Favorites are distinct pinned one-role profiles.</summary>
public sealed record ExportSummary(int Accounts, int Tenants, int Profiles, int Favorites, int Skipped)
{
    public const string SettingsLine = "Manual roles, app IDs and notification privacy";

    /// <summary>The page's lines, worded as on macOS; an empty pair is left out.</summary>
    public IReadOnlyList<string> Lines =>
        [.. new[] { Pair(Count(Accounts, "account"), Count(Tenants, "tracked tenant")), Pair(Count(Profiles, "personal profile"), Count(Favorites, "favorite")), SettingsLine }
            .OfType<string>()];

    /// <summary>What the format cannot carry and is left out, or null.</summary>
    public string? SkippedNote => Skipped == 0 ? null
        : $"{Skipped} item{(Skipped == 1 ? "" : "s")} can't be exported, such as Azure roles saved by name, and will be left out.";

    public static string? Count(int n, string noun) => n == 0 ? null : $"{n} {noun}{(n == 1 ? "" : "s")}";

    private static string? Pair(string? a, string? b) => a is null ? b : b is null ? a : $"{a} and {b}";
}

/// <summary>
/// Builds a v1 file from a state snapshot by allowlist: identities, tracked tenants, manual roles,
/// personal profiles and two preferences. Nothing else is read, so tokens, justifications, durations,
/// usage, history, caches, package records and managed values cannot leak into it.
/// </summary>
public static class ConfigurationExport
{
    /// <summary>
    /// The file for <paramref name="state"/>. A manual role or profile that v1 cannot express exactly
    /// (an Azure role saved by name, a profile naming a removed tenant, a repeated name) is left out
    /// whole and counted in <see cref="ExportSummary.Skipped"/>, never written partly.
    /// </summary>
    /// <param name="personalClientId">The user's own default client id; null when managed or unset.</param>
    /// <exception cref="ConfigurationException">The result would not read back as a valid v1 file.</exception>
    public static (ConfigurationV1 Config, ExportSummary Summary) Build(
        AppState state, bool hideNotificationDetails, string? personalClientId, DateTimeOffset now, string platform = "Windows")
    {
        ArgumentNullException.ThrowIfNull(state);
        var skipped = 0;
        var accounts = state.Identities.DistinctBy(i => i.Id).Select(i => new WireAccount(
            i.Id, Lower(i.HomeTenantId), i.Upn.Length > 0 ? i.Upn : i.DisplayName, Method(i.SignInMethod))).ToList();
        var accountIds = accounts.Select(a => a.HomeAccountId).ToHashSet(StringComparer.Ordinal);

        var tenants = state.Tenants
            .Where(t => accountIds.Contains(t.IdentityId))
            .Select(t => new WireTenant(t.IdentityId, Lower(t.TenantId), t.DisplayName.Trim().Length > 0 ? t.DisplayName : t.TenantId, t.DiscoveryMode))
            .DistinctBy(t => t.Key)
            .ToList();
        var pairs = tenants.Select(t => t.Key).ToHashSet();

        var manual = new List<WireManualRole>();
        foreach (var role in state.ManualRoles)
        {
            if (WireRoles.FromDevice(new RoleKey(role.TenantKey.IdentityId, role.TenantKey.TenantId, role.Scope)) is { } key
                && pairs.Contains(key.TenantKey) && manual.All(m => m.Key != key))
            {
                manual.Add(new WireManualRole(key, role.DisplayName.Trim().Length > 0 ? role.DisplayName : "Role"));
            }
            else
            {
                skipped += 1;
            }
        }

        var profiles = new List<WireProfile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in state.Profiles.Where(p => p.Source == ProfileSource.User))
        {
            var entries = profile.Entries.Select(e => WireRoles.FromDevice(e.RoleKey)).ToList();
            if (entries.Count == 0 || entries.Any(e => e is null || !pairs.Contains(e.TenantKey)) || !names.Add(ImportPlan.Normalized(profile.Name)))
            {
                skipped += 1;
                continue;
            }

            profiles.Add(new WireProfile(profile.Id, profile.Name, profile.Pinned, [.. entries.OfType<RoleKey>().Distinct()]));
        }

        var config = new ConfigurationV1(now, platform, accounts, tenants, manual, profiles,
            new WirePreferences(hideNotificationDetails, Guid.TryParseExact(personalClientId?.Trim(), "D", out var personal) ? personal.ToString("D") : null));
        // The same strict reader as import: an export that could not be imported is not written.
        _ = ConfigurationReader.Read(ConfigurationWriter.Write(config));
        return (config, Summarize(config, skipped));
    }

    public static ExportSummary Summarize(ConfigurationV1 config, int skipped = 0)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new ExportSummary(config.Accounts.Count, config.Tenants.Count,
            config.Profiles.Count(p => !p.IsFavorite),
            config.Profiles.Where(p => p.IsFavorite).Select(p => p.Entries[0]).Distinct().Count(),
            skipped);
    }

    /// <summary>"Elevate-Configuration-2026-12-16.elevate": the local date, never a name.</summary>
    public static string SuggestedFileName(DateTime localDate, bool encrypted) =>
        $"Elevate-Configuration-{localDate:yyyy-MM-dd}.{(encrypted ? "elevate" : "json")}";

    public static WireMethod Method(SignInMethod method) => method.Kind switch
    {
        SignInMethodKind.AzureCLI => new WireMethod(WireMethodKind.AzureCLI),
        SignInMethodKind.AzurePowerShell => new WireMethod(WireMethodKind.AzurePowerShell),
        SignInMethodKind.Custom => new WireMethod(WireMethodKind.Custom, Lower(method.CustomClientId!)),
        _ when method.PinnedClientId is { } pinned => new WireMethod(WireMethodKind.PinnedApp, Lower(pinned)),
        // The Settings registration, managed or not: its id is never copied into the account.
        _ => new WireMethod(WireMethodKind.OwnApp),
    };

    private static string Lower(string value) => Guid.TryParseExact(value.Trim(), "D", out var g) ? g.ToString("D") : value;
}

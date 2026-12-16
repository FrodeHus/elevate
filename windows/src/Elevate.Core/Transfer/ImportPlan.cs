using System.Security.Cryptography;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Storage;

namespace Elevate.Core.Transfer;

/// <summary>New: added on import. Same: already here, skipped. Review: needs a decision. Blocked: not imported, with a reason.</summary>
public enum ImportStatus { New, Same, Review, Blocked }

public enum ProfileChoice { Keep, SaveAs, Replace }

/// <summary>Later keeps the account disconnected with this device's default; Retain uses the file's client id.</summary>
public enum RegistrationChoice { Later, Retain }

/// <summary>
/// What the destination allows, captured when the plan is built. <see cref="Stamp"/> describes it,
/// so a commit can tell the policy changed since the review.
/// </summary>
public sealed record ImportPolicy(
    IReadOnlyCollection<string> ManagedProfileNames,
    Func<SignInMethod, bool> MethodAllowed,
    Func<string, bool> TenantAllowed,
    bool ClientIdManaged,
    bool CanPin,
    string DefaultClientId,
    bool HideNotificationDetails,
    string Stamp,
    IReadOnlyCollection<Guid>? ManagedProfileIds = null);

public sealed class AccountItem(WireAccount wire, ImportStatus status, string? reason)
{
    public WireAccount Wire { get; } = wire;
    public ImportStatus Status { get; } = status;
    public string? Reason { get; } = reason;
}

public sealed class TenantItem(WireTenant wire, ImportStatus status, string? reason)
{
    public WireTenant Wire { get; } = wire;
    public ImportStatus Status { get; } = status;
    public string? Reason { get; } = reason;
}

public sealed class ManualRoleItem(WireManualRole wire, RoleKey device, ImportStatus status, string? reason)
{
    public WireManualRole Wire { get; } = wire;
    public RoleKey Device { get; } = device;
    public ImportStatus Status { get; } = status;
    public string? Reason { get; } = reason;
}

/// <summary>One file profile. For a conflict, <see cref="Target"/> is what is on this device; the choice defaults to Keep.</summary>
public sealed class ProfileItem(WireProfile wire, IReadOnlyList<RoleKey> entries, ImportStatus status, string? reason, ActivationProfile? target, bool canReplace, string saveAsName)
{
    public WireProfile Wire { get; } = wire;
    /// <summary>The entries as this device stores them.</summary>
    public IReadOnlyList<RoleKey> Entries { get; } = entries;
    public ImportStatus Status { get; } = status;
    public string? Reason { get; } = reason;
    public ActivationProfile? Target { get; } = target;
    /// <summary>False for a managed name, or when the id and the name point at two different profiles.</summary>
    public bool CanReplace { get; } = canReplace;
    public ProfileChoice Choice { get; set; } = ProfileChoice.Keep;
    public string SaveAsName { get; set; } = saveAsName;
    public bool Reviewed { get; set; }
    /// <summary>Whether a pinned file profile is pinned here; cleared to resolve a pin overflow.</summary>
    public bool Pin { get; set; } = wire.Pinned;

    /// <summary>Added as a new profile: new in the file, or saved as a renamed copy.</summary>
    public bool Adds => Status == ImportStatus.New || (Status == ImportStatus.Review && Choice == ProfileChoice.SaveAs);
}

/// <summary>A new account whose file names a registration other than this device's default: never kept without a decision.</summary>
public sealed class RegistrationItem(WireAccount account, string clientId, string? retainBlocked)
{
    public WireAccount Account { get; } = account;
    public string ClientId { get; } = clientId;
    /// <summary>Why the organization's policy rules out keeping the file's id; null when it may be kept.</summary>
    public string? RetainBlocked { get; } = retainBlocked;
    public RegistrationChoice Choice { get; set; } = RegistrationChoice.Later;
    public bool Reviewed { get; set; }
}

/// <summary>The file's notification privacy differs from this device's; the device value stays unless the user opts in.</summary>
public sealed class PrivacyItem(bool fileValue)
{
    public bool FileValue { get; } = fileValue;
    public bool Adopt { get; set; }
}

public sealed record StatusCounts(int New, int Same, int Review);

/// <summary>What an import did. Unresolved: accounts left to choose a sign-in method.</summary>
public sealed record ImportResult(int Accounts, int Tenants, int ManualRoles, int Profiles, int Favorites, int Kept, int Replaced, int Renamed, int Blocked, int Unresolved, bool PrivacyChanged)
{
    /// <summary>The result page's summary in plain counts, worded as on macOS.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            static string? Count(int n, string noun) => ExportSummary.Count(n, noun);
            var lines = new List<string>();
            var added = new[] { Count(Accounts, "account"), Count(Tenants, "tracked tenant"), Count(ManualRoles, "manual role"), Count(Profiles, "personal profile"), Count(Favorites, "favorite") }
                .OfType<string>().ToList();
            if (added.Count > 0)
            {
                lines.Add((added.Count == 1 ? added[0] : string.Join(", ", added[..^1]) + " and " + added[^1]) + " added.");
            }

            if (Replaced > 0) lines.Add($"{Count(Replaced, "profile")} replaced.");
            if (Renamed > 0) lines.Add($"{Count(Renamed, "profile")} saved under a new name.");
            if (Kept > 0) lines.Add($"{Count(Kept, "existing item")} kept.");
            if (Blocked > 0) lines.Add($"{Count(Blocked, "item")} not imported.");
            if (PrivacyChanged) lines.Add("Notification privacy changed.");
            if (lines.Count == 0) lines.Add("No changes were needed.");
            return lines;
        }
    }
}

/// <summary>An imported account to connect: Set up when its method was left for later, Sign in otherwise.</summary>
public sealed record ConnectItem(string IdentityId, bool NeedsSetup);

public sealed record ImportOutcome(AppState State, bool? HideNotificationDetails, ImportResult Result, IReadOnlyList<ConnectItem> Connect);

/// <summary>
/// The merge of a validated file into this device's state: a pure diff that defaults to keeping
/// what is here, then <see cref="Apply"/> to a copy once every conflict, registration and pin
/// overflow is decided. Never deletes, never touches managed profiles, never chooses for the user.
/// </summary>
public sealed class ImportPlan
{
    // Worded as the macOS app words them.
    public const string IdentityMismatch = "This account's home tenant differs from the one on this device.";
    public const string TenantNotPermitted = "Your organization doesn't allow this tenant.";
    public const string AccountBlocked = "Its account can't be imported.";
    public const string TenantBlocked = "Its tenant can't be imported.";
    public const string ProfileBlocked = "Uses an account or tenant that can't be imported, so the whole profile is left out.";
    public const string ManagedName = "Your organization publishes a profile with this name.";
    public const string TwoTargets = "Its ID and its name match two different profiles on this device.";
    public const string ManagedClientId = "Your organization manages the app registration on this device.";
    public const string MethodNotPermitted = "Your organization doesn't allow this sign-in method.";
    public const string MethodNotPermittedLater = "Your organization doesn't allow this sign-in method. Choose one after import.";

    private readonly string _revision;

    private ImportPlan(ConfigurationV1 file, string revision)
    {
        File = file;
        _revision = revision;
    }

    public ConfigurationV1 File { get; }
    public IReadOnlyList<AccountItem> Accounts { get; private set; } = [];
    public IReadOnlyList<TenantItem> Tenants { get; private set; } = [];
    public IReadOnlyList<ManualRoleItem> ManualRoles { get; private set; } = [];
    public IReadOnlyList<ProfileItem> Profiles { get; private set; } = [];
    public IReadOnlyList<RegistrationItem> Registrations { get; private set; } = [];
    public PrivacyItem? Privacy { get; private set; }

    /// <summary>Pins still free on this device for imported profiles.</summary>
    public int FreePins { get; private set; }

    public static ImportPlan Build(AppState state, ConfigurationV1 file, ImportPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(policy);
        var plan = new ImportPlan(file, Revision(state, policy));

        // Accounts match on the stable home id and the home tenant; never on a UPN.
        var accounts = new List<AccountItem>();
        var registrations = new List<RegistrationItem>();
        foreach (var a in file.Accounts)
        {
            var existing = state.Identities.Find(i => i.Id == a.HomeAccountId);
            if (existing is not null)
            {
                accounts.Add(SameGuid(existing.HomeTenantId, a.HomeTenantId)
                    ? new AccountItem(a, ImportStatus.Same, null)
                    : new AccountItem(a, ImportStatus.Blocked, IdentityMismatch));
                continue;
            }

            var registration = Registration(a, file.Preferences, policy);
            // Imported anyway, disconnected: the user picks an allowed method when setting it up.
            var methodRefused = registration is null && !policy.MethodAllowed(a.Method.Kind switch
            {
                WireMethodKind.AzureCLI => SignInMethod.AzureCLI,
                WireMethodKind.AzurePowerShell => SignInMethod.AzurePowerShell,
                _ => SignInMethod.OwnApp,
            });
            accounts.Add(new AccountItem(a, ImportStatus.New, methodRefused ? MethodNotPermittedLater : null));
            if (registration is not null)
            {
                registrations.Add(registration);
            }
        }

        var blockedAccounts = accounts.Where(a => a.Status == ImportStatus.Blocked).ToDictionary(a => a.Wire.HomeAccountId, a => a.Reason!, StringComparer.Ordinal);

        // Tenants: the stored id spelling wins, so stored keys and imported ones stay equal.
        var tenantMap = new Dictionary<TenantKey, TenantKey>();
        var blockedPairs = new Dictionary<TenantKey, string>();
        var tenants = new List<TenantItem>();
        foreach (var t in file.Tenants)
        {
            var existing = state.Tenants.Find(s => s.IdentityId == t.Account && SameGuid(s.TenantId, t.TenantId));
            tenantMap[t.Key] = existing?.Key ?? t.Key;
            var reason = (blockedAccounts.ContainsKey(t.Account) ? AccountBlocked : null)
                ?? (existing is null && !policy.TenantAllowed(t.TenantId) ? TenantNotPermitted : null);
            if (reason is not null)
            {
                blockedPairs[t.Key] = reason;
            }

            tenants.Add(new TenantItem(t, reason is not null ? ImportStatus.Blocked : existing is null ? ImportStatus.New : ImportStatus.Same, reason));
        }

        // Each wire key maps to the stored key it equals under the export canonicalization, or a new stored form.
        var known = new Dictionary<RoleKey, RoleKey>();
        foreach (var key in state.ManualRoles.Select(r => new RoleKey(r.TenantKey.IdentityId, r.TenantKey.TenantId, r.Scope))
                     .Concat(state.Profiles.SelectMany(p => p.Entries.Select(e => e.RoleKey))))
        {
            if (WireRoles.FromDevice(key) is { } wire)
            {
                known.TryAdd(wire, key);
            }
        }

        RoleKey Device(RoleKey wire)
        {
            if (known.TryGetValue(wire, out var stored))
            {
                return stored;
            }

            var pair = tenantMap.GetValueOrDefault(wire.TenantKey, wire.TenantKey);
            return WireRoles.ToDevice(wire with { IdentityId = pair.IdentityId, TenantId = pair.TenantId });
        }

        var manual = file.ManualRoles.Select(m =>
        {
            var device = Device(m.Key);
            var reason = blockedPairs.ContainsKey(m.Key.TenantKey) ? TenantBlocked : null;
            var exists = state.ManualRoles.Any(r => r.TenantKey == device.TenantKey && r.Scope == device.Scope);
            return new ManualRoleItem(m, device, reason is not null ? ImportStatus.Blocked : exists ? ImportStatus.Same : ImportStatus.New, reason);
        }).ToList();

        var personal = state.Profiles.Where(p => p.Source == ProfileSource.User).ToList();
        var managed = policy.ManagedProfileNames.Select(Normalized).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = personal.Select(p => Normalized(p.Name)).Concat(managed).Concat(file.Profiles.Select(p => Normalized(p.Name)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var profiles = new List<ProfileItem>();
        foreach (var p in file.Profiles)
        {
            var entries = p.Entries.Select(Device).ToList();
            var name = Normalized(p.Name);
            var saveAs = UniqueName(p.Name.Trim(), taken);
            bool Identical(ActivationProfile d) => d.Entries.Select(e => e.RoleKey).ToHashSet().SetEquals(entries) && d.Entries.Count == entries.Count;

            if (p.Entries.Any(e => blockedPairs.ContainsKey(e.TenantKey)))
            {
                // A blocked dependency blocks the whole profile: never a partial one.
                profiles.Add(new ProfileItem(p, entries, ImportStatus.Blocked, ProfileBlocked, null, false, saveAs));
                continue;
            }

            var byId = personal.Find(d => d.Id == p.Id);
            var byName = personal.Find(d => Normalized(d.Name).Equals(name, StringComparison.OrdinalIgnoreCase));
            var same = (byId ?? byName) is { } match && Identical(match) && Normalized(match.Name).Equals(name, StringComparison.OrdinalIgnoreCase)
                // A renamed copy from an earlier import of the same file is not multiplied again.
                || personal.Any(d => Identical(d) && Normalized(d.Name).StartsWith(name + " (imported", StringComparison.OrdinalIgnoreCase));
            if (same)
            {
                profiles.Add(new ProfileItem(p, entries, ImportStatus.Same, null, byId ?? byName, false, saveAs));
            }
            else if (managed.Contains(name) || (policy.ManagedProfileIds?.Contains(p.Id) ?? false))
            {
                profiles.Add(new ProfileItem(p, entries, ImportStatus.Review, ManagedName, byId, false, saveAs));
            }
            else if (byId is null && byName is null)
            {
                profiles.Add(new ProfileItem(p, entries, ImportStatus.New, null, null, false, saveAs));
            }
            else
            {
                var conflict = byId is not null && byName is not null && byId.Id != byName.Id;
                var target = byName ?? byId!;
                profiles.Add(new ProfileItem(p, entries, ImportStatus.Review, conflict ? TwoTargets : Describe(target, entries, byName is not null), target, !conflict, saveAs));
            }
        }

        plan.Accounts = accounts;
        plan.Registrations = registrations;
        plan.Tenants = tenants;
        plan.ManualRoles = manual;
        plan.Profiles = profiles;
        plan.FreePins = Math.Max(0, ProfilePins.Limit - state.PinnedProfiles.Count);
        plan._takenNames = personal.Select(p => Normalized(p.Name)).Concat(managed).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (file.Preferences.HideNotificationDetails is { } hide && hide != policy.HideNotificationDetails)
        {
            plan.Privacy = new PrivacyItem(hide);
        }

        return plan;
    }

    /// <summary>One line on what differs between two profiles that share a name or an id, worded as on macOS.</summary>
    private static string Describe(ActivationProfile local, IReadOnlyList<RoleKey> file, bool sameName)
    {
        var lead = sameName ? "Same name" : "Same profile ID";
        var a = local.Entries.Select(e => e.RoleKey).ToHashSet();
        var b = file.ToHashSet();
        if (a.Count != b.Count)
        {
            return $"{lead}, different number of roles.";
        }

        var kinds = a.Where(k => !b.Contains(k)).Select(k => k.Scope.Kind).ToHashSet();
        return kinds.Count == 1 && kinds.Contains(RoleScopeKind.AzureResource) ? $"{lead}, different Azure scope." : $"{lead}, different roles.";
    }

    private static RegistrationItem? Registration(WireAccount account, WirePreferences preferences, ImportPolicy policy)
    {
        var ownAppBlocked = policy.ClientIdManaged ? ManagedClientId
            : !policy.CanPin || !policy.MethodAllowed(SignInMethod.OwnApp) ? MethodNotPermitted
            : null;
        return account.Method switch
        {
            { Kind: WireMethodKind.Custom, ClientId: { } id } =>
                new RegistrationItem(account, id, policy.MethodAllowed(SignInMethod.Custom(id)) ? null : MethodNotPermitted),
            { Kind: WireMethodKind.PinnedApp, ClientId: { } id } => new RegistrationItem(account, id, ownAppBlocked),
            // The file's own default differs from this device's: shown beside it, kept only on request.
            { Kind: WireMethodKind.OwnApp } when preferences.PersonalClientId is { } personal && !SameGuid(personal, policy.DefaultClientId) =>
                new RegistrationItem(account, personal, ownAppBlocked),
            _ => null,
        };
    }

    // MARK: Review state

    public StatusCounts AccountCounts => Count(Accounts.Select(a => a.Status));
    public StatusCounts TenantCounts => Count(Tenants.Select(t => t.Status));
    public StatusCounts ManualRoleCounts => Count(ManualRoles.Select(m => m.Status));

    /// <summary>Profiles that are not favorites.</summary>
    public StatusCounts ProfileCounts => Count(Profiles.Where(p => !p.Wire.IsFavorite).Select(p => p.Status));

    /// <summary>Each favorite role once, by the sidebar's single-entry predicate.</summary>
    public StatusCounts FavoriteCounts => Count(Profiles.Where(p => p.Wire.IsFavorite).DistinctBy(p => p.Wire.Entries[0]).Select(p => p.Status));

    public int BlockedCount =>
        Accounts.Count(a => a.Status == ImportStatus.Blocked) + Tenants.Count(t => t.Status == ImportStatus.Blocked)
        + ManualRoles.Count(m => m.Status == ImportStatus.Blocked) + Profiles.Count(p => p.Status == ImportStatus.Blocked);

    public IReadOnlyList<ProfileItem> Conflicts => [.. Profiles.Where(p => p.Status == ImportStatus.Review)];

    /// <summary>Pinned profiles the import would add, against <see cref="FreePins"/>.</summary>
    public int RequestedPins => Profiles.Count(p => p.Adds && p.Pin);

    public bool PinOverflow => RequestedPins > FreePins;

    /// <summary>Why a Save as name cannot be used; null when it can.</summary>
    public string? SaveAsProblem(ProfileItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var name = Normalized(item.SaveAsName);
        if (name.Length == 0)
        {
            return "Enter a name for the profile.";
        }

        var clash = Profiles.Any(p => p != item && (Normalized(p.Wire.Name).Equals(name, StringComparison.OrdinalIgnoreCase)
                                                   || (p.Adds && p.Choice == ProfileChoice.SaveAs && Normalized(p.SaveAsName).Equals(name, StringComparison.OrdinalIgnoreCase))))
                    || _takenNames.Contains(name);
        return clash ? "A profile with this name already exists." : null;
    }

    /// <summary>Names on this device, personal and published, that a renamed copy may not take.</summary>
    private HashSet<string> _takenNames = [];

    public bool NeedsReview => Conflicts.Any(c => !c.Reviewed) || Registrations.Any(r => !r.Reviewed);

    public bool CanCommit => !NeedsReview && !PinOverflow
        && Conflicts.Where(c => c.Choice == ProfileChoice.SaveAs).All(c => SaveAsProblem(c) is null);

    /// <summary>Whether importing would change anything; when not, the page offers Done.</summary>
    public bool HasChanges =>
        Accounts.Any(a => a.Status == ImportStatus.New) || Tenants.Any(t => t.Status == ImportStatus.New)
        || ManualRoles.Any(m => m.Status == ImportStatus.New) || Profiles.Any(p => p.Adds)
        || Conflicts.Any(c => c.Choice == ProfileChoice.Replace) || Privacy is { Adopt: true };

    /// <summary>Whether <paramref name="state"/> and <paramref name="policy"/> are still what this plan was reviewed against.</summary>
    public bool IsCurrent(AppState state, ImportPolicy policy) => Revision(state, policy) == _revision;

    // MARK: Apply

    /// <summary>
    /// The state after the import, built on a copy: <paramref name="current"/> is not touched.
    /// New accounts are stored disconnected. Replace keeps the target's id and pin and drops its
    /// remembered reason and durations; a renamed copy gets a new id.
    /// </summary>
    /// <exception cref="InvalidOperationException">A decision is still open.</exception>
    public ImportOutcome Apply(AppState current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!CanCommit)
        {
            throw new InvalidOperationException("The import still needs review");
        }

        var next = current.Clone();
        var connect = new List<ConnectItem>();
        foreach (var a in Accounts.Where(a => a.Status == ImportStatus.New))
        {
            var registration = Registrations.FirstOrDefault(r => r.Account == a.Wire);
            var retain = registration is { Choice: RegistrationChoice.Retain, RetainBlocked: null };
            var method = a.Wire.Method.Kind switch
            {
                WireMethodKind.AzureCLI => SignInMethod.AzureCLI,
                WireMethodKind.AzurePowerShell => SignInMethod.AzurePowerShell,
                WireMethodKind.Custom when retain => SignInMethod.Custom(registration!.ClientId),
                WireMethodKind.PinnedApp or WireMethodKind.OwnApp when retain => SignInMethod.PinnedApp(registration!.ClientId),
                _ => SignInMethod.OwnApp,
            };
            var setup = a.Wire.Method.Kind is WireMethodKind.Custom or WireMethodKind.PinnedApp && !retain;
            next.Identities.Add(new Identity(a.Wire.HomeAccountId, a.Wire.Upn, a.Wire.Upn, a.Wire.HomeTenantId, method,
                setup ? AccountState.SetupRequired : AccountState.Disconnected));
            connect.Add(new ConnectItem(a.Wire.HomeAccountId, setup));
        }

        foreach (var t in Tenants.Where(t => t.Status == ImportStatus.New))
        {
            var home = File.Accounts.First(a => a.HomeAccountId == t.Wire.Account).HomeTenantId;
            next.UpsertTenant(new TenantContext(t.Wire.Account, t.Wire.TenantId, t.Wire.DisplayName,
                SameGuid(home, t.Wire.TenantId) ? TenantSource.Home : TenantSource.Manual, t.Wire.DiscoveryMode));
        }

        foreach (var m in ManualRoles.Where(m => m.Status == ImportStatus.New))
        {
            next.ManualRoles.Add(new ManualRole(m.Device.TenantKey, m.Device.Scope, m.Wire.DisplayName));
        }

        int added = 0, favorites = 0, replaced = 0, renamed = 0, kept = 0;
        foreach (var p in Profiles)
        {
            var entries = p.Entries.Select(k => new ActivationProfile.Entry(k)).ToList();
            if (p.Adds)
            {
                // A file can't take over an id already on this device, published or personal.
                var copy = p.Status == ImportStatus.Review || next.Profiles.Any(d => d.Id == p.Wire.Id);
                next.Profiles.Add(new ActivationProfile(copy ? Guid.NewGuid() : p.Wire.Id, copy ? p.SaveAsName.Trim() : p.Wire.Name, entries, null, p.Wire.Pinned && p.Pin));
                if (copy)
                {
                    renamed += 1;
                }
                else if (p.Wire.IsFavorite && p.Pin)
                {
                    favorites += 1;
                }
                else
                {
                    added += 1;
                }
            }
            else if (p.Status == ImportStatus.Review && p.Choice == ProfileChoice.Replace && p.CanReplace && next.Profile(p.Target!.Id) is { } target)
            {
                target.Entries = entries;
                target.LastJustification = null;
                replaced += 1;
            }
            else if (p.Status is ImportStatus.Same or ImportStatus.Review)
            {
                kept += 1;
            }
        }

        kept += Accounts.Count(a => a.Status == ImportStatus.Same) + Tenants.Count(t => t.Status == ImportStatus.Same)
            + ManualRoles.Count(m => m.Status == ImportStatus.Same);
        var result = new ImportResult(
            connect.Count, Tenants.Count(t => t.Status == ImportStatus.New), ManualRoles.Count(m => m.Status == ImportStatus.New),
            added, favorites, kept, replaced, renamed, BlockedCount, connect.Count(c => c.NeedsSetup), Privacy is { Adopt: true });
        return new ImportOutcome(next, Privacy is { Adopt: true } privacy ? privacy.FileValue : null, result, connect);
    }

    // MARK: Helpers

    private static StatusCounts Count(IEnumerable<ImportStatus> statuses)
    {
        var all = statuses.ToList();
        return new StatusCounts(all.Count(s => s == ImportStatus.New), all.Count(s => s == ImportStatus.Same), all.Count(s => s == ImportStatus.Review));
    }

    /// <summary>The personal profile name comparator, with the macOS app's NFC: trimmed, canonical, compared case-insensitively.</summary>
    public static string Normalized(string name) => (name ?? string.Empty).Trim().Normalize(System.Text.NormalizationForm.FormC);

    /// <summary>"Name (imported)", then "Name (imported 2)" and so on, as on macOS.</summary>
    private static string UniqueName(string name, HashSet<string> taken)
    {
        var candidate = $"{name} (imported)";
        for (var n = 2; taken.Contains(Normalized(candidate)); n++)
        {
            candidate = $"{name} (imported {n})";
        }

        taken.Add(Normalized(candidate));
        return candidate;
    }

    private static bool SameGuid(string? a, string? b) =>
        Guid.TryParse(a, out var x) && Guid.TryParse(b, out var y) ? x == y : string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>The stored state's bytes and the policy stamp, hashed: any save or policy change since the review shows here.</summary>
    private static string Revision(AppState state, ImportPolicy policy) =>
        Convert.ToHexString(SHA256.HashData(AppStateStore.Encode(state))) + "|" + policy.Stamp + "|" + policy.HideNotificationDetails + "|" + policy.DefaultClientId;
}

using Elevate.Core;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Storage;

namespace Elevate.App.ViewModels;

/// <summary>Activation profiles. Port of <c>AppModel+Profiles.swift</c>.</summary>
public sealed partial class AppModel
{

    // MARK: Profiles

    /// <summary>
    /// The user's own profiles, then the ones the organization publishes. Managed profiles live
    /// only in memory: they are resolved on every read and never reach <c>state.json</c>.
    /// </summary>
    public IReadOnlyList<ActivationProfile> Profiles => [.. State.Profiles, .. ManagedProfiles];

    public ActivationProfile? Profile(Guid id) => State.Profile(id) ?? ManagedProfiles.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Bumped each time the user asks to run a profile, so an open Run window re-plans on that
    /// request and only then, never merely because it regained focus.
    /// </summary>
    public Dictionary<Guid, int> RunRequests { get; } = [];

    public void RequestRun(Guid id)
    {
        RunRequests[id] = RunRequests.GetValueOrDefault(id) + 1;
        Touch();
    }

    /// <summary>Stable, readable order: by account, then tenant, then kind, then name.</summary>
    private List<RoleKey> OrderedKeys(IEnumerable<RoleKey> keys) =>
        [.. keys
            .OrderBy(k => Identity(k.IdentityId)?.Upn ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(k => Tenant(k.TenantKey)?.DisplayName ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(k => k.Scope.Kind)
            .ThenBy(k => Role(k)?.DisplayName ?? string.Empty, StringComparer.Ordinal)];

    private ActivationProfile.Entry NewEntry(RoleKey key) => new(key, Remembered(key)?.LastDuration);

    /// <summary>The one refusal for a name a published profile already carries, worded as the CLI words it.</summary>
    public static string ManagedProfileRefusal(string name) =>
        $"'{name}' is published by your organization and cannot be changed.";

    /// <summary>
    /// Refuses a name a published profile already carries, so a user profile cannot shadow one —
    /// the CLI refuses the same name, and a state the app allowed must not error there. Returns
    /// the notice to show, or null when the name is free.
    /// </summary>
    private string? ManagedNameRefusal(string name) =>
        ManagedProfiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is { } published
            ? ManagedProfileRefusal(published.Name)
            : null;

    /// <summary>Why a new or renamed profile cannot carry <paramref name="name"/>; null when it can. Shown next to the name.</summary>
    public string? ProfileNameRefusal(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length == 0 ? "Enter a name for the profile." : ManagedNameRefusal(trimmed);
    }

    /// <summary>
    /// Saves the bulk selection as a profile and leaves select mode. Returns null on success, else
    /// why the name was refused, with the selection and select mode untouched for another try.
    /// Saving never activates anything. A pin that does not fit leaves the profile saved and says so.
    /// </summary>
    public string? SaveSelectedProfile(string name, IReadOnlyList<RoleKey> keys,
        IReadOnlyDictionary<RoleKey, TimeSpan>? durations = null, bool pin = false)
    {
        ArgumentNullException.ThrowIfNull(keys);
        // A role that became view-only or lost its eligibility since it was checked could never run.
        var blocked = keys.Where(k => !CanSelect(k)).ToList();
        if (blocked.Count > 0)
        {
            return $"{string.Join(", ", blocked.Select(SummaryName))} can no longer be activated here. Uncheck {(blocked.Count == 1 ? "it" : "them")} to save the profile.";
        }

        var before = Notice;
        if (SaveProfile(name, keys, durations) is not { } saved)
        {
            // The dialog shows the refusal itself; the panel's notice stays as it was.
            var refusal = Notice ?? "The profile could not be saved.";
            Notice = before;
            return refusal;
        }

        if (pin && !SetPinned(saved.Id, true))
        {
            Notice = $"\"{saved.Name}\" was saved but not pinned: Quick access holds {ProfilePins.Limit} pinned profiles.";
        }

        SelectMode = false;
        return null;
    }

    /// <summary>
    /// Saves a new profile, or returns null having set <see cref="Notice"/> when the organization
    /// publishes a profile by that name. <paramref name="durations"/> are the ones chosen in the
    /// form, capped at today's policy maximum; a role without one keeps the remembered duration.
    /// </summary>
    public ActivationProfile? SaveProfile(string name, IEnumerable<RoleKey> keys, IReadOnlyDictionary<RoleKey, TimeSpan>? durations = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var entries = OrderedKeys(keys).Select(key =>
        {
            if (durations is null || !durations.TryGetValue(key, out var chosen))
            {
                return NewEntry(key);
            }

            var maximum = (Role(key)?.Policy ?? RolePolicy.ManualDefault).MaximumDuration;
            return new ActivationProfile.Entry(key, chosen < maximum ? chosen : maximum);
        });
        var trimmed = (name ?? string.Empty).Trim();
        var final = trimmed.Length == 0 ? "Untitled profile" : trimmed;
        if (ManagedNameRefusal(final) is { } refusal)
        {
            Notice = refusal;
            return null;
        }

        var profile = new ActivationProfile(final, entries);
        State.UpsertProfile(profile);
        Persist();
        return profile;
    }

    public void UpdateProfile(Guid id, IEnumerable<RoleKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return;
        }

        var old = new Dictionary<RoleKey, ActivationProfile.Entry>();
        foreach (var entry in p.Entries)
        {
            old[entry.RoleKey] = entry;
        }

        p.Entries = [.. OrderedKeys(keys).Select(k => old.GetValueOrDefault(k) ?? NewEntry(k))];
        State.UpsertProfile(p);
        Persist();
    }

    /// <summary>
    /// Renames a profile. Returns why the name was refused, with the profile unchanged, else null;
    /// the editor shows the reason next to the name.
    /// </summary>
    public string? RenameProfile(Guid id, string name)
    {
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return null;
        }

        if (ProfileNameRefusal(name) is { } refusal)
        {
            return refusal;
        }

        p.Name = name.Trim();
        State.UpsertProfile(p);
        Persist();
        return null;
    }

    /// <summary>What deleting <paramref name="profile"/> takes with it, and that it ends no access.</summary>
    public string ProfileDeleteMessage(ActivationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var text = $"The profile and its {ProfileSummary.Caption(profile.Entries)} are removed.";
        if (profile.Pinned)
        {
            text += " It also leaves Quick access.";
        }

        if (Settings.HotKeyProfileId == profile.Id)
        {
            text += " The global shortcut will no longer run a profile.";
        }

        return text + " Current access is not changed.";
    }

    public void DeleteProfile(Guid id)
    {
        if (IsManagedProfile(id))
        {
            return;
        }

        var favorite = FavoriteRole(id);
        State.RemoveProfile(id);
        if (favorite is { } key)
        {
            State.RoleUsage = State.RoleUsage.Dismiss(key, UsageNow());
        }

        Persist();
        ForgetProfile(id);
        // The global shortcut pointed at a profile that no longer exists; drop the binding with it.
        if (Settings.HotKeyProfileId == id)
        {
            Settings.HotKeyProfileId = null;
            ApplyHotKey();
        }
    }

    /// <summary>
    /// Profiles shown in the flyout's sidebar, in list order. Pinned managed profiles come first
    /// and do not count against <see cref="ProfilePins.Limit"/>: the organization asked for them,
    /// so they never cost the user a pin of their own.
    /// </summary>
    public IReadOnlyList<ActivationProfile> PinnedProfiles => [.. ManagedProfiles.Where(p => p.Pinned), .. State.PinnedProfiles];

    /// <summary>
    /// Whether the user still has a pin slot free. Only the user's own pins count against
    /// <see cref="ProfilePins.Limit"/>; pinned managed profiles must not cost the user a slot here.
    /// </summary>
    public bool CanPinAnotherProfile => State.PinnedProfiles.Count < ProfilePins.Limit;

    /// <summary>
    /// Pins or unpins a profile. Returns false, changing nothing, when the pinned row is full
    /// (<see cref="ProfilePins.Limit"/>); the caller says so instead of silently ignoring the click.
    /// </summary>
    public bool SetPinned(Guid id, bool pinned)
    {
        var favorite = pinned ? null : FavoriteRole(id);
        if (IsManagedProfile(id) || !State.SetPinned(id, pinned))
        {
            return false;
        }

        if (favorite is { } key)
        {
            State.RoleUsage = State.RoleUsage.Dismiss(key, UsageNow());
        }

        Persist();
        return true;
    }

    /// <summary>
    /// The role of a favorite (a pinned one-role profile). Removing one, from the sidebar or a
    /// role row's star, is a decision: the usage log must not suggest the role again.
    /// </summary>
    private RoleKey? FavoriteRole(Guid id) =>
        State.Profiles.Find(p => p.Id == id) is { Pinned: true, Entries.Count: 1 } p ? p.Entries[0].RoleKey : null;

    public static bool IsSidebarFavorite(ActivationProfile profile) =>
        profile is { Source: ProfileSource.User, Pinned: true, Entries.Count: 1 };

    /// <summary>One star per role: a pinned one-role profile saved under another name stays in Manage profiles only.</summary>
    public IReadOnlyList<ActivationProfile> SidebarFavorites => [.. State.Profiles.Where(IsSidebarFavorite).DistinctBy(p => p.Entries[0].RoleKey)];
    public IReadOnlyList<ActivationProfile> SidebarProfiles => [.. Profiles.Where(p => !IsSidebarFavorite(p))];

    /// <summary>A favorite role is a pinned one-role profile of the user's own, so it runs, syncs and unpins like any other pinned profile.</summary>
    public bool IsFavorite(RoleKey key) => FavoriteProfile(key) is { Pinned: true };

    private ActivationProfile? FavoriteProfile(RoleKey key) =>
        State.Profiles.Find(p => p.Entries.Count == 1 && p.Entries[0].RoleKey == key);

    /// <summary>
    /// Pins a one-role profile for <paramref name="key"/> (reusing one that exists), or unpins it.
    /// Returns false, having set <see cref="Notice"/>, when it could not be pinned.
    /// </summary>
    public bool SetFavorite(RoleKey key, string name, bool favorite)
    {
        var profile = FavoriteProfile(key);
        if (!favorite)
        {
            if (profile is null) return true;
            // What the star made, the star removes; a profile the user renamed or bound to the shortcut is only unpinned.
            if (profile.Name == name && Settings.HotKeyProfileId != profile.Id)
            {
                DeleteProfile(profile.Id);
                return true;
            }

            return SetPinned(profile.Id, false);
        }

        // Checked before saving, so a full row does not leave an unpinned profile behind.
        if (profile is not { Pinned: true } && !CanPinAnotherProfile)
        {
            Notice = $"The sidebar holds {ProfilePins.Limit} favorites and pinned profiles in total. Remove one to add {name}.";
            return false;
        }

        profile ??= SaveProfile(name, [key]);
        return profile is not null && SetPinned(profile.Id, true);
    }

    /// <summary>
    /// Reorders the user's profiles. The managed ones are listed after them and cannot be moved,
    /// so offsets that reach into that tail are ignored rather than applied to the wrong profile.
    /// </summary>
    public void MoveProfiles(IEnumerable<int> fromOffsets, int toOffset)
    {
        ArgumentNullException.ThrowIfNull(fromOffsets);
        var count = State.Profiles.Count;
        var offsets = fromOffsets.ToList();
        if (offsets.Any(o => o >= count) || toOffset > count)
        {
            return;
        }

        State.MoveProfiles(offsets, toOffset);
        Persist();
    }

    /// <summary>The keyboard's way to reorder: one step up or down among the user's own profiles.</summary>
    public void MoveProfile(Guid id, bool up)
    {
        var i = State.Profiles.FindIndex(p => p.Id == id);
        if (i < 0 || (up ? i == 0 : i == State.Profiles.Count - 1))
        {
            return;
        }

        MoveProfiles([i], up ? i - 1 : i + 2);
        Touch();
    }

    // MARK: In-place editing (the Profiles window)

    /// <summary>
    /// Adds roles to a profile after the entries it already has, whose order and durations stay
    /// as they are. Keys already present are ignored.
    /// </summary>
    public void AddProfileEntries(Guid id, IEnumerable<RoleKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return;
        }

        var existing = p.Entries.Select(e => e.RoleKey).ToHashSet();
        var added = OrderedKeys(keys.Where(k => !existing.Contains(k)).Distinct());
        if (added.Count == 0)
        {
            return;
        }

        p.Entries.AddRange(added.Select(NewEntry));
        State.UpsertProfile(p);
        Persist();
        Touch();
    }

    public void RemoveProfileEntry(Guid id, RoleKey key)
    {
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return;
        }

        p.Entries.RemoveAll(e => e.RoleKey == key);
        State.UpsertProfile(p);
        Persist();
        Touch();
    }

    /// <summary>The duration the next run proposes for one entry; null falls back to memory or the policy.</summary>
    public void SetProfileEntryDuration(Guid id, RoleKey key, TimeSpan? duration)
    {
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return;
        }

        var index = p.Entries.FindIndex(e => e.RoleKey == key);
        if (index < 0)
        {
            return;
        }

        p.Entries[index] = p.Entries[index] with { LastDuration = duration };
        State.UpsertProfile(p);
        Persist();
    }

    /// <summary>Which profile the global shortcut runs; null unbinds it. The key itself is recorded in Settings.</summary>
    public void SetHotKeyProfile(Guid? id)
    {
        Settings.HotKeyProfileId = id;
        ApplyHotKey();
        Touch();
    }

    /// <summary>
    /// A draft's plan is a snapshot: rows with no role, planned while <paramref name="key"/> was
    /// still being read, are planned again once it is not, or they would say "loading…" until the
    /// form is reopened.
    /// </summary>
    internal void ReplanUnloadedRows(TenantKey key)
    {
        foreach (var (id, session) in RunSessions)
        {
            if (session.Running || session.Finished || !session.Items.Any(i => i.RoleKey.TenantKey == key && i.Role is null))
            {
                continue;
            }

            var fresh = Plan(id);
            session.Items = [.. session.Items.Select(old => old.RoleKey.TenantKey == key && old.Role is null
                ? fresh.FirstOrDefault(f => f.RoleKey == old.RoleKey) ?? old
                : old)];
        }
    }

    public IReadOnlyList<ProfilePlanItem> Plan(Guid profileId)
    {
        if (Profile(profileId) is not { } p)
        {
            return [];
        }

        var rolesByKey = new Dictionary<RoleKey, EligibleRole>();
        foreach (var list in Roles.Values)
        {
            foreach (var r in list)
            {
                rolesByKey[r.Key] = r;
            }
        }

        var memoryByKey = new Dictionary<RoleKey, RoleMemory>();
        foreach (var m in State.Memory)
        {
            memoryByKey[m.RoleKey] = m;
        }

        // Only a refresh in flight is "loading": a tenant nothing is reading — signed out, removed,
        // unknown here — would otherwise load forever.
        var loadedTenants = p.Entries.Select(e => e.RoleKey.TenantKey).Where(k => !Busy.Contains(k)).ToHashSet();
        // Active keeps an ended activation for a grace period; a plan must not call it already active.
        var live = Active.Where(a => !a.Value.HasLapsed(DateTimeOffset.Now)).ToDictionary(a => a.Key, a => a.Value);
        return ProfilePlanner.Plan(p, rolesByKey, live, memoryByKey, loadedTenants);
    }

    /// <summary>
    /// Activates the plan's Activate items, then remembers the reason and each duration on the
    /// profile. Returns the outcomes of that activation so callers can report on them.
    /// </summary>
    public async Task<IReadOnlyList<ActivationOutcome>> RunProfileAsync(
        Guid id, IReadOnlyList<ProfilePlanItem> items, string justification, TicketInfo? ticket,
        DateTimeOffset? startDateTime = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        var generation = ConfigGeneration;
        var preflightFailures = new List<ActivationOutcome>();
        var unavailable = new HashSet<RoleKey>();
        // Active keeps an ended activation for a grace period; it must not make this run skip the role.
        foreach (var item in items.Where(i => i.Disposition == ProfilePlanDisposition.Activate
            && Active.TryGetValue(i.RoleKey, out var known) && known.HasLapsed(DateTimeOffset.Now)))
        {
            Active.RemoveAll(a => a.RoleKey == item.RoleKey && a.HasLapsed(DateTimeOffset.Now));
            StopWatchingPropagation(item.RoleKey);
        }

        // A plan may have been open while another client activated one of its entries.
        foreach (var group in items.Where(i => i.Disposition == ProfilePlanDisposition.Activate)
            .GroupBy(i => (i.RoleKey.TenantKey, i.RoleKey.Scope.Kind)))
        {
            if (Identity(group.Key.TenantKey.IdentityId) is not { } identity
                || Tenant(group.Key.TenantKey) is not { } tenant
                || Coordinator.Provider(group.Key.Kind) is not { } provider) continue;
            try
            {
                var current = await provider.ActiveAssignmentsAsync(identity, tenant, ct);
                if (generation != ConfigGeneration) return [];
                foreach (var assignment in current.Where(a => !IsStaleRead(a, Deactivated.TryGetValue(a.RoleKey, out var d) ? d : null)))
                    Active[assignment.RoleKey] = assignment;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (generation != ConfigGeneration) return [];
                foreach (var item in group)
                {
                    unavailable.Add(item.RoleKey);
                    var result = new ActivationResult.Failed(new PimException(PimErrorKind.Unexpected,
                        $"Could not verify existing assignments: {Describe(ex)}"));
                    Progress[item.RoleKey] = result;
                    preflightFailures.Add(new ActivationOutcome(item.RoleKey, result));
                }
            }
        }
        var runName = Profile(id)?.Name ?? "Profile";
        var startedAt = DateTimeOffset.UtcNow;
        var requests = items
            // A cached failure is not access: the run retries it, as the activation path itself allows.
            .Where(i => i.Disposition == ProfilePlanDisposition.Activate
                && ActivationSkipReason(i.RoleKey) is null && !unavailable.Contains(i.RoleKey))
            .Select(i => new ActivationRequest(i.RoleKey, i.Duration, justification, ticket, i.Role?.Policy.AuthenticationContext, startDateTime))
            .ToList();
        var run = new ProfileRun(Guid.NewGuid(), id, runName, startedAt, []);
        if (requests.Count > 0) State.ProfileRuns.Add(run);
        IReadOnlyList<ActivationOutcome> outcomes = [.. preflightFailures, .. (requests.Count == 0 ? [] : await ActivateAsync(requests, ct, run.Id))];
        Touch();
        // A managed profile is the organization's document; nothing is remembered onto it. The
        // per-role memory the activation writes is unaffected.
        if (IsManagedProfile(id) || State.Profile(id) is not { } p)
        {
            return outcomes;
        }

        p.LastJustification = justification;
        foreach (var item in items.Where(i => i.Disposition is not (ProfilePlanDisposition.NotEligible or ProfilePlanDisposition.NotLoaded)))
        {
            // Rekey may have moved a manual Azure entry onto the key the provider resolved, so the
            // planned key can be gone. Fall back to the one active key of the same tenant carrying
            // the same display name; ambiguity means we leave the remembered duration alone.
            var index = p.Entries.FindIndex(e => e.RoleKey == item.RoleKey);
            if (index < 0 && !Active.ContainsKey(item.RoleKey) && item.Role?.DisplayName is { } name)
            {
                var candidates = Active.Keys.Where(candidate =>
                    candidate.TenantKey == item.RoleKey.TenantKey && Role(candidate)?.DisplayName == name
                    && p.Entries.Any(e => e.RoleKey == candidate)).ToList();
                if (candidates.Count == 1)
                {
                    index = p.Entries.FindIndex(e => e.RoleKey == candidates[0]);
                }
            }

            if (index >= 0)
            {
                p.Entries[index] = p.Entries[index] with { LastDuration = item.Duration };
            }
        }

        State.UpsertProfile(p);
        Persist();
        return outcomes;
    }
}

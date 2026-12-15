using Elevate.App.Services;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

public enum TenantMarkKind { None, Active, Error }

public enum SyncState { Synced, Syncing, Attention, Offline }

/// <summary>What the sidebar shows beside a tenant: its active count, else an error dot.</summary>
public readonly record struct TenantMark(TenantMarkKind Kind, int Count);

/// <summary>Data behind Home and the sidebar. Port of <c>AppModel+Home.swift</c>.</summary>
public sealed partial class AppModel
{
    /// <summary>Entra refuses to deactivate a role for this long after it started.</summary>
    public static readonly TimeSpan DeactivationLock = TimeSpan.FromMinutes(5);

    /// <summary>
    /// "Active now": soonest first, narrowed by the panel search and optionally to one tenant and
    /// its pivot's kinds; null is every tenant and every kind.
    /// </summary>
    /// <summary>
    /// The rows of "Active now": the active assignments, plus any an Extend is replacing right now.
    /// Activation deactivates first, which takes the role out of <see cref="Active"/>; its row stays
    /// while the form under it is still running.
    /// </summary>
    public IReadOnlyList<ActiveAssignment> ActiveRows(TenantKey? tenant)
    {
        var items = ActiveAssignments(tenant);
        var extending = _activationSessions.Values
            .Where(s => s.Running && s.Extending is { } a && InActiveList(a, tenant)
                && items.All(i => i.Id != a.Id))
            .Select(s => s.Extending!)
            .ToList();
        return extending.Count == 0 ? items : [.. items, .. extending];
    }

    /// <summary>Null is every tenant and every kind (Home has no pivot); a tenant's list holds the selected pivot's kinds only.</summary>
    private bool InActiveList(ActiveAssignment a, TenantKey? tenant) =>
        tenant is not { } t || (a.RoleKey.TenantKey == t && Kinds(PanelTab).Contains(a.RoleKey.Scope.Kind));

    public IReadOnlyList<ActiveAssignment> ActiveAssignments(TenantKey? tenant)
    {
        var ordered = ActiveSummary.Order(Active.All.Where(a => InActiveList(a, tenant)));
        if (!IsFiltering)
        {
            return ordered;
        }

        return
        [
            .. ordered.Where(a => Role(a.RoleKey) is { } r
                ? MatchesFilter(r)
                : PanelFilter.Matches(SearchQuery, SummaryName(a.RoleKey))),
        ];
    }

    /// <summary>The condition under which a row offers Extend: past the deactivation lock, inside the extend window, no approval needed.</summary>
    public bool CanExtendNow(RoleKey key, DateTimeOffset now) =>
        Assignment(key) is { } a
        && !Active.HasSeveralActive(key)
        && DeactivationLock - (now - a.StartDateTime) <= TimeSpan.Zero
        && ExtendWindow.CanExtend(a, Role(key)?.Policy ?? RolePolicy.ManualDefault, now);

    /// <summary>What a one-click Extend would send ("4 h · the reason"); null when Extend opens the form instead.</summary>
    public string? ExtendSummary(RoleKey key) =>
        Role(key) is { } role
        && QuickActivate.Decide(role, Remembered(key), Managed.MinimumJustificationLength) is QuickActivateDecision.Ready { Requests: [var request, ..] }
            ? string.Join(" · ", new[] { Countdown.Label(request.Duration), request.Justification }.Where(s => s.Length > 0))
            : null;

    /// <summary>The soonest-expiring active row, when it is the one Extend applies to.</summary>
    public ActiveAssignment? HeroAssignment(DateTimeOffset now) =>
        ActiveAssignments(null).FirstOrDefault() is { } first && CanExtendNow(first.RoleKey, now) ? first : null;

    /// <remarks>Whatever the search says: a query filters Active access, it does not empty it.</remarks>
    public bool HomeIsEmpty => ApprovalsIn(null).Count == 0 && !Active.All.Any();

    /// <summary>Every entry Active now can show, whatever the filter, so it matches the per-tenant marks.</summary>
    public int TotalActiveCount => ActiveNowCount();

    /// <summary>
    /// The footer's line, from what the refresh actually did: never "synced" over a failed or
    /// withheld read. <paramref name="now"/> is the footer's own clock.
    /// </summary>
    public (SyncState State, string Text) SyncStatus(DateTimeOffset now)
    {
        if (!IsOnline) return (SyncState.Offline, "Offline · showing what was last read");
        if (Busy.Count > 0) return (SyncState.Syncing, "Syncing…");
        if (Identities.Any(i => NeedsSignIn(i.Id))) return (SyncState.Attention, "Sign-in needed · some rows may be out of date");
        var failed = State.Tenants.Count(t => TenantErrors.ContainsKey(t.Key) || t.LastDiscoveryError is not null);
        if (failed > 0) return (SyncState.Attention, $"{failed} tenant{(failed == 1 ? string.Empty : "s")} could not be read · showing what was last read");
        if (LastRefresh == DateTimeOffset.MinValue) return (SyncState.Syncing, "Not synced yet");
        var minutes = (int)(now - LastRefresh).TotalMinutes;
        return (SyncState.Synced, minutes < 1 ? "Synced just now" : $"Synced {minutes} min ago");
    }

    public bool ProfilesCollapsed => Settings.CollapsedProfiles;

    public bool TenantsCollapsed => Settings.CollapsedTenants;

    public void ToggleProfilesSection()
    {
        Settings.CollapsedProfiles = !Settings.CollapsedProfiles;
        Touch();
    }

    public void ToggleTenantsSection()
    {
        Settings.CollapsedTenants = !Settings.CollapsedTenants;
        Touch();
    }

    /// <summary>The warning glyph on a collapsed Tenants header: an account must sign in again or a tenant failed.</summary>
    public bool TenantsNeedAttention =>
        Identities.Any(i => NeedsSignIn(i.Id)) || TenantErrors.Count > 0 || Identities.SelectMany(i => TenantsFor(i.Id)).Any(t => t.LastDiscoveryError is not null);

    public TenantMark SidebarMark(TenantKey key)
    {
        var n = ActiveNowCount(key);
        return n > 0 ? new TenantMark(TenantMarkKind.Active, n)
            : (TenantErrors.GetValueOrDefault(key) ?? Tenant(key)?.LastDiscoveryError) is not null ? new TenantMark(TenantMarkKind.Error, 0)
            : new TenantMark(TenantMarkKind.None, 0);
    }
}

using Elevate.App.Services;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>The browse list's second filter. All is the default: eligible and active rows together.</summary>
public enum StatusFilter { All, Eligible, Active }

/// <summary>A subscription choice is an account, a tenant and a subscription scope; names are only what is shown.</summary>
public readonly record struct SubscriptionChoice(TenantKey Tenant, string Scope);

public sealed record SubscriptionInfo(SubscriptionChoice Choice, string SubscriptionId, string? Name)
{
    public string Title => Name ?? SubscriptionId;
}

/// <summary>One line of the browse list: an assignment instance in its eligibility's place, or the eligibility itself.</summary>
public sealed record BrowseRow(EligibleRole Role, ActiveAssignment? Assignment);

/// <summary>The one projection behind the browse list and Active access. Port of the browse half of <c>AppModel+Panel.swift</c>.</summary>
public sealed partial class AppModel
{
    private StatusFilter _statusFilter;
    private SubscriptionChoice? _subscriptionFilter;

    public StatusFilter StatusFilter
    {
        get => _statusFilter;
        set
        {
            if (_statusFilter != value)
            {
                _statusFilter = value;
                Touch();
            }
        }
    }

    /// <summary>The Azure tab's subscription; null is all of them, management groups included.</summary>
    public SubscriptionChoice? SubscriptionFilter
    {
        get => _subscriptionFilter;
        set
        {
            if (_subscriptionFilter != value)
            {
                _subscriptionFilter = value;
                Touch();
            }
        }
    }

    /// <summary>Back to everything in the current place: both All values, all subscriptions, no query.</summary>
    public void ResetFilters()
    {
        PanelTab = PanelTab.All;
        _statusFilter = StatusFilter.All;
        _subscriptionFilter = null;
        SearchQuery = string.Empty;
        Touch();
    }

    /// <summary>Something other than place and kind narrows the list, so an empty tenant is hidden and an empty list offers the reset.</summary>
    public bool IsNarrowing => IsFiltering || _statusFilter != StatusFilter.All || _subscriptionFilter is not null;

    /// <summary>A query or a chosen subscription shows every match in its place, without touching what the user opened or closed.</summary>
    public bool RevealsBranches => IsFiltering || _subscriptionFilter is not null;

    // MARK: Subscriptions

    private static ArmScopeSegment? SubscriptionSegment(RoleKey key) =>
        key.Scope is AzureResourceScope azure
            ? ArmScope.Segments(azure.Scope).FirstOrDefault(s => s.Kind == ArmScopeKind.Subscription)
            : null;

    /// <summary>
    /// The tenant's subscriptions, from every Azure eligibility and assignment whatever the filters
    /// say: the picker's choices and the measure for the expansion defaults.
    /// </summary>
    public IReadOnlyList<SubscriptionInfo> Subscriptions(TenantKey tenantKey)
    {
        var found = new Dictionary<string, SubscriptionInfo>(StringComparer.Ordinal);
        foreach (var role in Catalogue(tenantKey))
        {
            if (SubscriptionSegment(role.Key) is not { } segment)
            {
                continue;
            }

            var id = segment.Scope.ToLowerInvariant();
            // A caption names the role's own scope, so only a role on the subscription itself knows its name.
            var name = ((AzureResourceScope)role.Key.Scope).Scope.ToLowerInvariant() == id ? ArmScope.DisplayName(role.Detail) : null;
            if (!found.TryGetValue(id, out var known) || (known.Name is null && name is not null))
            {
                found[id] = new SubscriptionInfo(new SubscriptionChoice(tenantKey, id), segment.Name, name);
            }
        }

        return [.. found.Values.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.SubscriptionId, StringComparer.Ordinal)];
    }

    /// <summary>The picker's choices for the current place: one tenant's, or every tracked tenant's in list order.</summary>
    public IReadOnlyList<(TenantContext Tenant, IReadOnlyList<SubscriptionInfo> Subscriptions)> SubscriptionChoices =>
    [
        .. (ScopeTenant is { } scope && Tenant(scope) is { } only ? [only] : Identities.SelectMany(i => TenantsFor(i.Id)))
            .Select(t => (t, Subscriptions(t.Key)))
            .Where(g => g.Item2.Count > 0),
    ];

    /// <summary>What tells two subscriptions with one name apart: the end of the id, or all of it when the ends match too.</summary>
    public static IReadOnlyDictionary<SubscriptionChoice, string> SubscriptionLabels(IEnumerable<SubscriptionInfo> subscriptions)
    {
        var labels = new Dictionary<SubscriptionChoice, string>();
        static string End(SubscriptionInfo s) => s.SubscriptionId[Math.Max(0, s.SubscriptionId.Length - 8)..].ToLowerInvariant();
        foreach (var same in subscriptions.GroupBy(s => s.Title, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()))
        {
            foreach (var s in same)
            {
                if (same.Count < 2 || s.Name is null)
                {
                    labels[s.Choice] = s.Title;
                    continue;
                }

                var unique = same.Count(o => End(o) == End(s)) == 1;
                labels[s.Choice] = $"{s.Title} · {(unique ? s.SubscriptionId[Math.Max(0, s.SubscriptionId.Length - 8)..] : s.SubscriptionId)}";
            }
        }

        return labels;
    }

    /// <summary>The name of the subscription a role's scope sits in, when some row told us one.</summary>
    public string? SubscriptionName(RoleKey key) =>
        SubscriptionSegment(key) is { } segment
            ? Subscriptions(key.TenantKey).FirstOrDefault(s => s.Choice.Scope == segment.Scope.ToLowerInvariant())?.Name
            : null;

    /// <summary>
    /// First sight of a tenant: up to three subscriptions are all open; with more, only those that
    /// hold an active assignment. Counted over the whole inventory, whatever is filtered.
    /// </summary>
    public bool DefaultExpanded(TenantKey tenantKey, string scope, ArmScopeKind kind) =>
        kind != ArmScopeKind.Subscription
        || Subscriptions(tenantKey).Count <= 3
        || Active.All.Any(a => a.Status.Kind == AssignmentStatusKind.Active && a.RoleKey.TenantKey == tenantKey
            && a.RoleKey.Scope is AzureResourceScope held && ArmScope.IsAtOrUnder(held.Scope, scope));

    /// <summary>Fixes the defaults for subscriptions seen for the first time, once the tenant has been read.</summary>
    internal void LatchScopeDefaults(TenantKey tenantKey)
    {
        foreach (var s in Subscriptions(tenantKey))
        {
            ScopeDefaults.TryAdd(ScopeNodeKey(tenantKey, s.Choice.Scope), DefaultExpanded(tenantKey, s.Choice.Scope, ArmScopeKind.Subscription));
        }
    }

    // MARK: Rows

    /// <summary>
    /// The tenant's eligibilities, then a stand-in for each entitlement known only from an
    /// assignment: active through another path, or active while the catalogue is empty.
    /// </summary>
    public IReadOnlyList<EligibleRole> Catalogue(TenantKey tenantKey)
    {
        var eligible = RolesFor(tenantKey);
        var known = eligible.Select(r => r.Key).ToHashSet();
        var activeOnly = ActiveSummary.Order(Active.All.Where(a => a.RoleKey.TenantKey == tenantKey))
            .Where(a => known.Add(a.RoleKey))
            .Select(StandIn)
            .OrderBy(r => r.DisplayName, StringComparer.Ordinal)
            .ToList();
        return activeOnly.Count == 0 ? eligible : [.. eligible, .. activeOnly];
    }

    /// <summary>A role row for an assignment with no eligibility loaded, from what the assignment itself says.</summary>
    public EligibleRole StandIn(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new EligibleRole(a.RoleKey, SummaryName(a.RoleKey), RoleSource.Discovered, RolePolicy.ManualDefault,
            Detail: a.ScopeCaption, IsPrivileged: PrivilegedRoles.IsKnown(a.RoleKey.Scope));
    }

    /// <summary>The instances a role's row gives way to under the current Status: all of them, or only the active ones.</summary>
    public IReadOnlyList<ActiveAssignment> RowAssignments(RoleKey key)
    {
        var all = Active.Instances(key);
        if (all.Count == 0)
        {
            return all;
        }

        var ordered = ActiveSummary.Order(all);
        // A failed attempt is not in the summary order; it still has its row.
        var shown = ordered.Concat(all.Where(a => ordered.All(o => o.Id != a.Id)));
        return [.. _statusFilter == StatusFilter.Active ? shown.Where(a => a.Status.Kind == AssignmentStatusKind.Active) : shown];
    }

    /// <summary>One line per instance in the eligibility's place, or the eligibility itself.</summary>
    public IReadOnlyList<BrowseRow> Rows(EligibleRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        var instances = RowAssignments(role.Key);
        return instances.Count == 0 ? [new BrowseRow(role, null)] : [.. instances.Select(a => new BrowseRow(role, a))];
    }

    public IReadOnlyList<BrowseRow> BrowseRows(TenantKey tenantKey, PanelTab tab) => [.. RolesFor(tenantKey, tab).SelectMany(Rows)];

    /// <summary>Lines and active lines among <paramref name="roles"/>, counted before anything is collapsed.</summary>
    public (int Rows, int Active) RowCounts(IEnumerable<EligibleRole> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        int rows = 0, active = 0;
        foreach (var role in roles)
        {
            var instances = RowAssignments(role.Key);
            rows += Math.Max(instances.Count, 1);
            active += instances.Count(a => a.Status.Kind == AssignmentStatusKind.Active);
        }

        return (rows, active);
    }

    private bool MatchesStatus(RoleKey key) => _statusFilter switch
    {
        StatusFilter.Active => Active.Instances(key).Any(a => a.Status.Kind == AssignmentStatusKind.Active),
        // Nothing current and nothing on its way; a failed attempt leaves the role eligible.
        StatusFilter.Eligible => !InFlight.Contains(key) && Active.Instances(key).All(a => a.Status.Kind == AssignmentStatusKind.Failed),
        _ => true,
    };

    private bool MatchesSubscription(RoleKey key) =>
        _subscriptionFilter is not { } chosen
        // A management group assignment is not in any subscription, whatever it reaches.
        || (key.TenantKey == chosen.Tenant && key.Scope is AzureResourceScope azure && ArmScope.IsAtOrUnder(azure.Scope, chosen.Scope));

    /// <summary>Every tenant the list draws, in order: one combined account and tenant heading each.</summary>
    public IReadOnlyList<TenantContext> ListTenants => [.. VisibleIdentities.SelectMany(i => VisibleTenants(i.Id))];

    /// <summary>Lines in the current place under the current filters.</summary>
    public int BrowseRowCount => ListTenants.Sum(t => RowCounts(RolesFor(t.Key, PanelTab)).Rows);

    // MARK: Active access

    /// <summary>Whether an assignment's row survives the search: the same fields a browse row is matched on.</summary>
    public bool MatchesQuery(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return MatchesFilter(Role(a.RoleKey) ?? StandIn(a));
    }

    /// <summary>
    /// Active access: the instances in effect now, by account and tenant in list order, soonest to
    /// end first. A row being extended stays in place while its replacement is requested.
    /// </summary>
    public IReadOnlyList<(TenantKey Tenant, IReadOnlyList<ActiveAssignment> Rows)> ActiveAccessGroups
    {
        get
        {
            var current = Active.All.Where(a => a.Status.Kind == AssignmentStatusKind.Active).ToList();
            var extending = _activationSessions.Values.Where(s => s.Running && s.Extending is not null).Select(s => s.Extending!)
                .Where(a => current.All(c => c.Id != a.Id));
            var rows = ActiveSummary.Order(current).Concat(ActiveSummary.Order(extending)).Where(MatchesQuery).ToList();
            var order = Identities.SelectMany(i => TenantsFor(i.Id)).Select(t => t.Key).ToList();
            var grouped = rows.GroupBy(a => a.RoleKey.TenantKey).ToDictionary(g => g.Key, g => (IReadOnlyList<ActiveAssignment>)[.. g]);
            // A tenant no longer tracked still shows what is active in it.
            var unknown = grouped.Keys.Where(k => !order.Contains(k)).OrderBy(k => k.ToString(), StringComparer.Ordinal);
            return [.. order.Where(grouped.ContainsKey).Concat(unknown).Select(k => (k, grouped[k]))];
        }
    }

    /// <summary>Requests on their way: scheduled, awaiting approval, provisioning. Listed apart from what is active.</summary>
    public IReadOnlyList<ActiveAssignment> RequestRows =>
        [.. ActiveSummary.Order(Active.All.Where(a => a.Status.Kind != AssignmentStatusKind.Active)).Where(MatchesQuery)];

    /// <summary>My requests: <see cref="RequestRows"/> in the chosen account and tenant.</summary>
    public IReadOnlyList<ActiveAssignment> AccessRequestRows =>
        [.. RequestRows.Where(a => AccessScope is not { } s || a.RoleKey.TenantKey == s)];

    /// <summary>Instances in effect now; requests, schedules and failures are not access.</summary>
    public int ActiveNowCount(TenantKey? tenant = null) =>
        Active.All.Count(a => a.Status.Kind == AssignmentStatusKind.Active && !a.HasLapsed(DateTimeOffset.Now)
            && (tenant is not { } t || a.RoleKey.TenantKey == t));
}

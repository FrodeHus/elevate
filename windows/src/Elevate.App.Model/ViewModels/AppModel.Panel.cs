using Elevate.App.Services;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>The panel's app-wide banners, most urgent first.</summary>
public enum PanelBanner { None, StartupError, Offline, SignIn, Update }

/// <summary>Pivots, collapse state, search, visibility and selection. Port of <c>AppModel+Panel.swift</c>.</summary>
public sealed partial class AppModel
{
    // MARK: Tabs and collapse state

    /// <summary>The list the panel shows; the bulk selection survives switching so a selection can span pivots.</summary>
    /// <remarks>Each tenant's own view remembers its kind; All tenants has a preference of its own.</remarks>
    public PanelTab PanelTab
    {
        get => ScopeTenant is { } tenant ? Settings.TenantTab(tenant) : Settings.PanelTab;
        set
        {
            if (PanelTab == value)
            {
                return;
            }

            if (ScopeTenant is { } tenant)
            {
                Settings.SetTenantTab(tenant, value);
            }
            else
            {
                Settings.PanelTab = value;
            }

            // The subscription picker exists on Azure only; a filter with no control must not linger.
            if (value != PanelTab.Azure)
            {
                _subscriptionFilter = null;
            }

            OnPropertyChanged();
            Touch();
        }
    }

    public bool CollapsedActive => Settings.CollapsedActive;

    /// <summary>Tenants folded away in Active access; not kept between launches, as on macOS.</summary>
    public HashSet<TenantKey> CollapsedActiveGroups { get; } = [];

    public void ToggleActiveGroup(TenantKey key)
    {
        if (!CollapsedActiveGroups.Remove(key))
        {
            CollapsedActiveGroups.Add(key);
        }

        Touch();
    }

    public void ToggleActive()
    {
        Settings.CollapsedActive = !Settings.CollapsedActive;
        Touch();
    }

    public static string Title(PanelTab tab) => tab switch
    {
        PanelTab.All => "All",
        PanelTab.Roles => "Entra",
        PanelTab.Azure => "Azure",
        PanelTab.Apps => "Apps",
        _ => "Groups",
    };

    public static IReadOnlySet<RoleScopeKind> Kinds(PanelTab tab) => tab switch
    {
        PanelTab.All => AllKinds,
        PanelTab.Roles => EntraKinds,
        PanelTab.Azure => AzureKinds,
        PanelTab.Apps => AppKinds,
        _ => GroupKinds,
    };

    private static readonly HashSet<RoleScopeKind> AllKinds = [RoleScopeKind.EntraDirectory, RoleScopeKind.AzureResource, RoleScopeKind.Group, RoleScopeKind.AppRole];
    private static readonly HashSet<RoleScopeKind> EntraKinds = [RoleScopeKind.EntraDirectory];
    private static readonly HashSet<RoleScopeKind> AppKinds = [RoleScopeKind.AppRole];
    private static readonly HashSet<RoleScopeKind> AzureKinds = [RoleScopeKind.AzureResource];
    private static readonly HashSet<RoleScopeKind> GroupKinds = [RoleScopeKind.Group];

    public void ToggleTenant(TenantKey key)
    {
        if (!CollapsedTenants.Remove(key))
        {
            CollapsedTenants.Add(key);
        }

        Touch();
    }

    public void ToggleIdentity(string id)
    {
        if (!CollapsedIdentities.Remove(id))
        {
            CollapsedIdentities.Add(id);
        }

        Touch();
    }

    // MARK: The Azure pivot's scope tree

    /// <summary>
    /// The Azure pivot's eligibilities for one tenant, as the management group / subscription /
    /// resource group / resource tree the scope strings already describe. Built from the filtered
    /// rows, so a search narrows the tree rather than sitting beside it.
    /// </summary>
    public IReadOnlyList<ScopeNode> AzureTree(TenantKey tenantKey) =>
        ScopeTree.Build(RolesFor(tenantKey, PanelTab.Azure));

    /// <summary>The same tree for a subset of those roles, as the Rarely used group draws its own.</summary>
    public IReadOnlyList<ScopeNode> AzureTree(IEnumerable<EligibleRole> roles) => ScopeTree.Build(roles);

    /// <summary>Keep single-role scopes inline and identify subscriptions with matching display names.</summary>
    public IEnumerable<(ScopeTreeEntry Entry, string? Caption)> AzureRows(TenantKey tenant) =>
        AzureRows(tenant, RolesFor(tenant, PanelTab.Azure));

    /// <summary>The same rows for a subset of the tenant's Azure roles: the main list or the Rarely used group.</summary>
    public IEnumerable<(ScopeTreeEntry Entry, string? Caption)> AzureRows(TenantKey tenant, IEnumerable<EligibleRole> roles)
    {
        var entries = ScopeTree.Flatten(AzureTree(roles), n => IsScopeCollapsed(tenant, n));
        var suffixes = new Dictionary<ScopeNode, string>();
        var subscriptions = entries.Select(e => e.Node!).Distinct()
            .Where(n => n.Kind == ArmScopeKind.Subscription && n.DisplayName is not null);
        foreach (var group in subscriptions.GroupBy(n => n.Title, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            foreach (var matches in group.GroupBy(n => n.Name[Math.Max(0, n.Name.Length - 8)..], StringComparer.OrdinalIgnoreCase))
            {
                foreach (var node in matches)
                {
                    suffixes[node] = " · " + (matches.Count() == 1 ? matches.Key : node.Name);
                }
            }
        }

        foreach (var entry in entries)
        {
            var node = entry.Node!;
            var suffix = suffixes.GetValueOrDefault(node);
            string? caption = entry.Role is null ? node.Title + suffix
                : node.Kind == ArmScopeKind.Subscription && ScopeTree.IsRendered(node) ? null
                : suffix is null ? entry.Role.Detail : (entry.Role.Detail ?? node.Title) + suffix;
            yield return (entry, caption);
        }
    }

    public static IReadOnlyList<PanelTab> Categories { get; } = Array.AsReadOnly<PanelTab>(
        [PanelTab.Roles, PanelTab.Azure, PanelTab.Groups, PanelTab.Apps]);

    public bool IsCategoryCollapsed(TenantKey key, PanelTab tab) =>
        PanelTab == PanelTab.All && !IsFiltering && Settings.IsCategoryCollapsed(key, tab);

    public void ToggleCategory(TenantKey key, PanelTab tab)
    {
        if (PanelTab != PanelTab.All || IsFiltering || !Categories.Contains(tab)) return;
        Settings.ToggleCategory(key, tab);
        Touch();
    }

    /// <summary>Keyboard navigation follows the same categories as the list.</summary>
    public IReadOnlyList<RoleKey> ListRows(TenantKey tenantKey)
    {
        // A collapsed Rarely used group hides its rows from keyboard movement and from Select all.
        IEnumerable<EligibleRole> Shown(PanelTab tab)
        {
            var (main, rare) = FoldedRoles(tenantKey, tab);
            return IsRarelyUsedExpanded(tenantKey, tab) ? [.. main, .. rare] : main;
        }

        IEnumerable<RoleKey> Azure()
        {
            var (main, rare) = FoldedRoles(tenantKey, PanelTab.Azure);
            var groups = IsRarelyUsedExpanded(tenantKey, PanelTab.Azure) ? new[] { main, rare } : [main];
            return groups.SelectMany(g => ScopeTree.Flatten(AzureTree(g), n => IsScopeCollapsed(tenantKey, n)))
                .Where(e => e.Role is not null).Select(e => e.Role!.Key);
        }

        IEnumerable<RoleKey> Keys(PanelTab tab) => Shown(tab).Select(r => r.Key);

        return PanelTab switch
        {
            PanelTab.All => [.. Categories.Where(tab => !IsCategoryCollapsed(tenantKey, tab))
                .SelectMany(tab => tab == PanelTab.Azure ? Azure() : Keys(tab))],
            PanelTab.Azure => [.. Azure()],
            var tab => [.. Keys(tab)],
        };
    }

    /// <summary>The All tab mixes kinds, so a group row says which of its two accesses it is.</summary>
    public string? GroupCaption(RoleKey key) => key.Scope is GroupScope g
        ? g.AccessId == GroupAccess.Owner ? "Group ownership" : "Group membership"
        : null;

    /// <summary>A scope node's collapsed state is per tenant: the same scope can be reached by two accounts.</summary>
    public static string ScopeNodeKey(TenantKey tenantKey, ScopeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return ScopeNodeKey(tenantKey, node.Scope);
    }

    public static string ScopeNodeKey(TenantKey tenantKey, string scope) =>
        $"{tenantKey.IdentityId}|{tenantKey.TenantId}|{(scope ?? string.Empty).ToLowerInvariant()}";

    /// <summary>
    /// While a search is running every match stays visible in its place in the tree, so a closed
    /// node does not hide a row the user is looking at.
    /// </summary>
    /// <remarks>The user's own choice first, shared by All and Azure; otherwise the default for the tenant's size.</remarks>
    public bool IsScopeCollapsed(TenantKey tenantKey, ScopeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (RevealsBranches)
        {
            return false;
        }

        var key = ScopeNodeKey(tenantKey, node);
        return !(Settings.ScopeExpanded(key)
            ?? (ScopeDefaults.TryGetValue(key, out var latched) ? latched : DefaultExpanded(tenantKey, node.Scope, node.Kind)));
    }

    public void ToggleScope(TenantKey tenantKey, ScopeNode node)
    {
        // What a search or a picked subscription opened is temporary; it is not a choice to save.
        if (RevealsBranches)
        {
            return;
        }

        Settings.SetScopeExpanded(ScopeNodeKey(tenantKey, node), IsScopeCollapsed(tenantKey, node));
        Touch();
    }

    // MARK: Search

    public bool IsFiltering => PanelFilter.IsActive(SearchQuery);

    private bool MatchesFilter(EligibleRole role)
    {
        if (!IsFiltering)
        {
            return true;
        }

        var tenantName = Tenant(role.Key.TenantKey)?.DisplayName ?? role.Key.TenantId;
        var upn = Identity(role.Key.IdentityId)?.Upn ?? string.Empty;
        // Everything the row shows: the subscription a child scope sits in, and an assignment's source group.
        List<string> extra = [];
        if (SubscriptionName(role.Key) is { } subscription)
        {
            extra.Add(subscription);
        }

        foreach (var a in Active.Instances(role.Key))
        {
            if (a.Source?.GroupName is { } group) extra.Add(group);
            if (a.ScopeCaption is { } caption) extra.Add(caption);
        }

        return PanelFilter.Matches(SearchQuery, role, tenantName, upn, extra);
    }

    // MARK: Visibility

    public IReadOnlyList<EligibleRole> RolesFor(TenantKey tenantKey, PanelTab tab)
    {
        var kinds = Kinds(tab);
        // Place, kind, status, subscription and query, all at once.
        return [.. Catalogue(tenantKey).Where(r => kinds.Contains(r.Key.Scope.Kind) && MatchesStatus(r.Key) && MatchesSubscription(r.Key) && MatchesFilter(r))];
    }

    /// <summary>While filtering, only tenants with a matching row in the current pivot; otherwise all of them.</summary>
    public IReadOnlyList<TenantContext> VisibleTenants(string identityId)
    {
        var all = TenantsFor(identityId);
        if (ScopeTenant is { } scope)
        {
            all = [.. all.Where(t => t.Key == scope)];
        }

        if (!IsNarrowing)
        {
            return all;
        }

        return [.. all.Where(t => RolesFor(t.Key, PanelTab).Count > 0)];
    }

    public IReadOnlyList<Identity> VisibleIdentities
    {
        get
        {
            if (!IsNarrowing)
            {
                return ScopeTenant is { } scope ? [.. Identities.Where(i => i.Id == scope.IdentityId)] : Identities;
            }

            return [.. Identities.Where(i => VisibleTenants(i.Id).Count > 0)];
        }
    }

    // MARK: Summary

    /// <summary>
    /// Whether to mark a role as privileged: the loaded role's flag, or the ids when the role is not loaded
    /// (an Active now row after a restart) or the service did not yield the flag. The one place views ask.
    /// </summary>
    public bool IsPrivileged(RoleKey key) => Role(key) is { } r ? PrivilegedRoles.IsPrivileged(r) : PrivilegedRoles.IsKnown(key.Scope);

    /// <summary>Name for the summary row; before the eligible list has loaded only the key is known.</summary>
    public string SummaryName(RoleKey key)
    {
        if (Role(key) is { } r)
        {
            return r.DisplayName;
        }

        return key.Scope switch
        {
            EntraDirectoryScope e => e.RoleDefinitionId,
            AzureResourceScope a => $"{a.RoleDefinitionId.Split('/').LastOrDefault() ?? a.RoleDefinitionId} @ {a.Scope}",
            GroupScope g => $"{g.GroupId} ({(g.AccessId == GroupAccess.Owner ? "owner" : "member")})",
            AppRoleScope a => $"{a.AppRoleId} @ {a.ServicePrincipalId}",
            _ => key.ToString(),
        };
    }

    /// <summary>Active assignments of the pivot's kinds, for the pivot labels' counts.</summary>
    public int ActiveCount(PanelTab tab)
    {
        var kinds = Kinds(tab);
        return Active.All.Count(a => a.Status.Kind == AssignmentStatusKind.Active && kinds.Contains(a.RoleKey.Scope.Kind));
    }

    /// <summary>Active roles of one tenant in the current pivot, for the header's "N active".</summary>
    public int ActiveCount(TenantKey key) =>
        RolesFor(key, PanelTab).Count(r => Assignment(r.Key)?.Status.Kind == AssignmentStatusKind.Active);

    // MARK: Selection

    public int SelectionCount => Selection.Count;

    /// <summary>Per-kind counts of the bulk selection, for the cross-pivot hint in the bulk bar.</summary>
    public (int Entra, int Azure, int Groups, int Apps) SelectionBreakdown
    {
        get
        {
            int entra = 0, azure = 0, groups = 0, apps = 0;
            foreach (var key in Selection)
            {
                switch (key.Scope.Kind)
                {
                    case RoleScopeKind.EntraDirectory:
                        entra++;
                        break;
                    case RoleScopeKind.AppRole:
                        apps++;
                        break;
                    case RoleScopeKind.AzureResource:
                        azure++;
                        break;
                    default:
                        groups++;
                        break;
                }
            }

            return (entra, azure, groups, apps);
        }
    }

    /// <summary>Noun for the bulk bar: roles and groups can be selected together across pivots.</summary>
    public string SelectionNoun
    {
        get
        {
            var kinds = Selection.Select(k => k.Scope.Kind).ToHashSet();
            if (kinds.Count == 0)
            {
                return "role";
            }

            if (kinds.Count == 1 && kinds.Contains(RoleScopeKind.Group))
            {
                return "group";
            }

            return kinds.Contains(RoleScopeKind.Group) ? "item" : "role";
        }
    }

    /// <summary>Where a scope node's checkbox stands: nothing under it chosen, some of it, or all of it.</summary>
    public enum SubtreeSelection { None, Some, All }

    /// <summary>
    /// The roles a scope node's checkbox acts on: everything at or below it that can be chosen.
    /// A view-only role is not something the checkbox can take, so it is left out of both the
    /// count and the toggle.
    /// </summary>
    public IReadOnlyList<RoleKey> SubtreeKeys(ScopeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return [.. node.AllRoles.Select(r => r.Key).Where(CanSelect)];
    }

    /// <summary>
    /// Whether a role's own checkbox would be enabled. An active, scheduled or pending role can be
    /// chosen too, so it can be saved to a profile; a bulk activation skips it (<see cref="SelectionToActivate"/>).
    /// Only a real eligibility counts: an assignment with none behind it (active-only, permanent)
    /// is not something a profile could activate again.
    /// </summary>
    public bool CanSelect(RoleKey key) => CanActivate(key) && Role(key) is not null;

    /// <summary>Where a checked role stands: what saving and activating would each do with it.</summary>
    public SelectionState SelectionState(RoleKey key) => !CanSelect(key) ? ViewModels.SelectionState.Unavailable : Assignment(key)?.Status.Kind switch
    {
        null => ViewModels.SelectionState.Ready,
        AssignmentStatusKind.Active => ViewModels.SelectionState.Active,
        AssignmentStatusKind.Scheduled => ViewModels.SelectionState.Scheduled,
        AssignmentStatusKind.PendingApproval => ViewModels.SelectionState.PendingApproval,
        AssignmentStatusKind.PendingProvisioning => ViewModels.SelectionState.Provisioning,
        _ => ViewModels.SelectionState.Retry,
    };

    /// <summary>What Save as profile takes: every checked role, in a stable order. Blocked (<see cref="SelectionBlocked"/>) while one of them no longer resolves to an eligibility.</summary>
    public IReadOnlyList<RoleKey> SelectionToSave => [.. Selection.OrderBy(k => k.ToString(), StringComparer.Ordinal)];

    /// <summary>A checked role no longer resolves to an eligibility: neither action runs until it is removed.</summary>
    public bool SelectionBlocked => Selection.Any(k => !CanSelect(k));

    /// <summary>
    /// The part of the selection a bulk activation acts on: roles already active, scheduled or
    /// awaiting approval are skipped. A failed one is tried again.
    /// </summary>
    public IReadOnlyList<RoleKey> SelectionToActivate =>
        SelectionBlocked ? [] : [.. SelectionToSave.Where(k => SelectionState(k).Activates())];

    /// <summary>The checked roles as the review page lists them: per tenant in sidebar order, roles in list order.</summary>
    public IReadOnlyList<(TenantKey Tenant, IReadOnlyList<RoleKey> Keys)> ReviewGroups
    {
        get
        {
            var byTenant = Selection.GroupBy(k => k.TenantKey).ToDictionary(g => g.Key, g => g.ToList());
            var known = State.Tenants.Select(t => t.Key).Where(byTenant.ContainsKey).ToList();
            var gone = byTenant.Keys.Except(known).OrderBy(k => k.ToString(), StringComparer.Ordinal);
            return [.. known.Concat(gone).Select(tenant =>
            {
                var order = RolesFor(tenant).Select(r => r.Key).ToList();
                int At(RoleKey k) => order.IndexOf(k) is var i && i < 0 ? int.MaxValue : i;
                IReadOnlyList<RoleKey> keys = [.. byTenant[tenant].OrderBy(At).ThenBy(k => k.ToString(), StringComparer.Ordinal)];
                return (tenant, keys);
            })];
        }
    }

    /// <summary>"3 roles · 2 tenants · 2 accounts" under the review page's title.</summary>
    public string ReviewCaption
    {
        get
        {
            static string N(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
            return string.Join(" · ",
                N(Selection.Count, "role"),
                N(Selection.Select(k => k.TenantKey).Distinct().Count(), "tenant"),
                N(Selection.Select(k => k.IdentityId).Distinct().Count(), "account"));
        }
    }

    /// <summary>The line under the review list: what saving takes and what activating leaves alone.</summary>
    public string ReviewNote
    {
        get
        {
            var summary = SelectionSummary;
            var skipped = summary.Active + summary.Waiting;
            var all = summary.Selected == 1 ? "A profile includes the 1 role." : $"A profile includes all {summary.Selected} roles.";
            return skipped == 0 ? all : $"{all} Activation skips {skipped} that {(skipped == 1 ? "is" : "are")} already active or on {(skipped == 1 ? "its" : "their")} way.";
        }
    }

    /// <summary>
    /// A press of Activate on the role list goes to the review page first when part of what it
    /// would act on is out of sight: in another tenant, or hidden by the search and filters.
    /// </summary>
    public bool ActivationNeedsReview =>
        !ReviewingSelection && (SelectionSummary.Hidden > 0 || Selection.Select(k => k.TenantKey).Distinct().Count() > 1);

    /// <summary>What the bulk bar counts: checked, checked but out of view, and what a bulk activation acts on or skips.</summary>
    public SelectionSummary SelectionSummary
    {
        get
        {
            var listed = ListTenants.SelectMany(t => RolesFor(t.Key, PanelTab)).Select(r => r.Key).ToHashSet();
            var states = Selection.Select(SelectionState).ToList();
            return new SelectionSummary(
                Selection.Count, Selection.Count(k => !listed.Contains(k)), states.Count(s => s.Activates()),
                Active: states.Count(s => s == ViewModels.SelectionState.Active),
                Waiting: states.Count(s => s is ViewModels.SelectionState.Scheduled or ViewModels.SelectionState.PendingApproval or ViewModels.SelectionState.Provisioning),
                Unavailable: states.Count(s => s == ViewModels.SelectionState.Unavailable),
                Elsewhere: ScopeTenant is { } scoped ? Selection.Count(k => k.TenantKey != scoped) : 0);
        }
    }

    public SubtreeSelection SubtreeState(ScopeNode node)
    {
        var keys = SubtreeKeys(node);
        if (keys.Count == 0)
        {
            return SubtreeSelection.None;
        }

        var chosen = keys.Count(Selection.Contains);
        if (chosen == 0)
        {
            return SubtreeSelection.None;
        }

        return chosen == keys.Count ? SubtreeSelection.All : SubtreeSelection.Some;
    }

    /// <summary>
    /// "Select every eligibility under this scope", and pressing it again lets them all go. A
    /// partly chosen subtree fills up rather than emptying: the checkbox is offering the rest.
    /// Returns how many keys the press added or removed, for the confirmation the row shows.
    /// </summary>
    public int ToggleSubtree(ScopeNode node)
    {
        var keys = SubtreeKeys(node);
        if (keys.Count == 0)
        {
            return 0;
        }

        var changed = 0;
        if (SubtreeState(node) == SubtreeSelection.All)
        {
            changed = keys.Count(Selection.Remove);
        }
        else
        {
            foreach (var key in keys)
            {
                if (Selection.Add(key))
                {
                    changed++;
                }
            }
        }

        if (changed > 0)
        {
            Touch();
        }

        return changed;
    }

    /// <summary>A checked role can always be let go, even one that has since become unavailable.</summary>
    public void ToggleSelection(RoleKey key)
    {
        if (!Selection.Remove(key) && CanSelect(key))
        {
            Selection.Add(key);
        }

        Touch();
    }

    /// <summary>Clear: unchecks everything and stays in select mode.</summary>
    public void ClearSelection()
    {
        Selection.Clear();
        Touch();
    }
}

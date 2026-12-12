using Elevate.App.Services;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>
/// What the local usage log says about the role list: which roles fold into "Rarely used" and which
/// are worth suggesting as favourites. Recording happens where discovery and activation already are.
/// </summary>
public sealed partial class AppModel
{
    /// <summary>The clock the usage rules read; tests set it.</summary>
    public Func<DateTimeOffset> UsageNow { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>Unused for 90 days and not otherwise in play: active, starred, or part of a profile.</summary>
    public bool IsRarelyUsed(RoleKey key) =>
        State.RoleUsage.IsUnused(key, UsageNow())
        && !Active.ContainsKey(key)
        && !State.Profiles.Any(p => p.Entries.Any(e => e.RoleKey == key));

    /// <summary>
    /// (main, rare) for one tenant and tab. <c>Rare</c> is empty while searching, or when fewer than
    /// <see cref="RoleUsageLog.MinimumGroup"/> roles qualify; then <c>Main</c> is every role.
    /// </summary>
    public (IReadOnlyList<EligibleRole> Main, IReadOnlyList<EligibleRole> Rare) FoldedRoles(TenantKey tenant, PanelTab tab)
    {
        var all = RolesFor(tenant, tab);
        if (IsFiltering)
        {
            return (all, []);
        }

        var rare = all.Where(r => IsRarelyUsed(r.Key)).ToList();
        return rare.Count < RoleUsageLog.MinimumGroup ? (all, []) : ([.. all.Where(r => !IsRarelyUsed(r.Key))], rare);
    }

    /// <summary>
    /// The scope node a header stands for within the tree it was drawn from: the main list's or the
    /// Rarely used group's. The same scope can head both, each acting on its own roles only.
    /// </summary>
    public ScopeNode? ScopeNodeIn(TenantKey tenant, string scope, bool rare)
    {
        var (main, rareRoles) = FoldedRoles(tenant, PanelTab.Azure);
        return Find(AzureTree(rare ? rareRoles : main), scope);

        static ScopeNode? Find(IEnumerable<ScopeNode> nodes, string scope)
        {
            foreach (var node in nodes)
            {
                if (node.Scope.Equals(scope, StringComparison.OrdinalIgnoreCase)) return node;
                if (Find(node.Children, scope) is { } found) return found;
            }

            return null;
        }
    }

    public bool IsRarelyUsedExpanded(TenantKey tenant, PanelTab tab) => Settings.IsRarelyUsedExpanded(tenant, tab);

    public void ToggleRarelyUsed(TenantKey tenant, PanelTab tab)
    {
        Settings.ToggleRarelyUsed(tenant, tab);
        Touch();
    }

    /// <summary>Roles activated directly three times in 30 days that could be starred, while the sidebar has room.</summary>
    public IReadOnlyList<EligibleRole> SuggestedFavorites
    {
        get
        {
            if (!CanPinAnotherProfile)
            {
                return [];
            }

            return [.. State.RoleUsage.SuggestionCandidates(UsageNow())
                .Where(k => !IsFavorite(k))
                .Select(k => RolesFor(k.TenantKey).FirstOrDefault(r => r.Key == k))
                .OfType<EligibleRole>()
                .Take(RoleUsageLog.MaxSuggestions)];
        }
    }

    /// <summary>Opens a suggested role's card where the list draws it: All tenants, browsing, on a tab that lists its kind.</summary>
    public void ShowSuggestion(RoleKey key)
    {
        BrowseAllTenants();
        if (!Kinds(PanelTab).Contains(key.Scope.Kind))
        {
            PanelTab = PanelTab.All;
        }

        ExpandActivation(key, ActivationCardPlace.RoleList);
    }

    public void DismissSuggestion(RoleKey key)
    {
        State.RoleUsage = State.RoleUsage.Dismiss(key, UsageNow());
        Persist();
    }
}

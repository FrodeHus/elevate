import Foundation
import ElevateCore

/// What the local usage log says about the role list: which roles fold into "Rarely used" and which
/// are worth suggesting as favourites. Recording happens where discovery and activation already are.
@MainActor
extension AppModel {
    /// Unused for 90 days and not otherwise in play: active, starred, or part of a profile.
    func isRarelyUsed(_ key: RoleKey) -> Bool {
        state.roleUsage.isUnused(key, now: usageNow())
            && active[key] == nil
            && !state.profiles.contains { $0.entries.contains { $0.roleKey == key } }
    }

    /// (main, rare) for one tenant and tab. `rare` is empty while searching, or when fewer than
    /// `RoleUsageLog.minimumGroup` roles qualify; then `main` is every role.
    func foldedRoles(for tenant: TenantKey, tab: PanelTab) -> (main: [EligibleRole], rare: [EligibleRole]) {
        let all = roles(for: tenant, tab: tab)
        guard !isFiltering else { return (all, []) }
        let rare = all.filter { isRarelyUsed($0.key) }
        guard rare.count >= RoleUsageLog.minimumGroup else { return (all, []) }
        return (all.filter { !isRarelyUsed($0.key) }, rare)
    }

    func isRarelyUsedExpanded(_ tab: PanelTab, in tenant: TenantKey) -> Bool {
        settings.expandedRarelyUsed[tenant]?.contains(tab) == true
    }

    func toggleRarelyUsed(_ tab: PanelTab, in tenant: TenantKey) {
        var expanded = settings.expandedRarelyUsed[tenant] ?? []
        if !expanded.insert(tab).inserted { expanded.remove(tab) }
        settings.expandedRarelyUsed[tenant] = expanded.isEmpty ? nil : expanded
    }

    /// Roles activated directly three times in 30 days that could be starred, while the sidebar has room.
    var suggestedFavorites: [EligibleRole] {
        guard canPinAnotherProfile else { return [] }
        return state.roleUsage.suggestionCandidates(now: usageNow())
            .compactMap { key in isFavorite(key) ? nil : role(for: key) }
            .prefix(RoleUsageLog.maxSuggestions).map { $0 }
    }

    /// Opens a suggested role's card where the list draws it: All tenants, browsing, on a tab that lists its kind.
    func showSuggestion(_ key: RoleKey) {
        select(.allTenants)
        browsing = true
        if !Self.kinds(for: panelTab).contains(key.scope.kind) { panelTab = .all }
        expandActivation(key, in: .roleList)
    }

    func dismissSuggestion(_ key: RoleKey) {
        state.roleUsage.dismiss(key, now: usageNow())
        persist()
    }
}

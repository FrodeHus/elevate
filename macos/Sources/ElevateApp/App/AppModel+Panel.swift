import Foundation
import ElevateCore

@MainActor
extension AppModel {
    // MARK: Tabs and collapse state

    /// The list the panel shows; the bulk selection survives switching so a profile can span tabs.
    var panelTab: PanelTab {
        get { settings.panelTab }
        set { settings.panelTab = newValue }
    }

    var collapsedActive: Bool { settings.collapsedActive }
    func toggleActive() { settings.collapsedActive.toggle() }

    var collapsedApprovals: Bool { settings.collapsedApprovals }
    func toggleApprovals() { settings.collapsedApprovals.toggle() }

    static func kinds(for tab: PanelTab) -> Set<RoleScopeKind> {
        switch tab {
        case .all: [.entraDirectory, .azureResource, .group, .appRole]
        case .roles: [.entraDirectory]
        case .azure: [.azureResource]
        case .groups: [.group]
        case .apps: [.appRole]
        }
    }

    func toggleTenant(_ key: TenantKey) { if collapsedTenants.contains(key) { collapsedTenants.remove(key) } else { collapsedTenants.insert(key) } }
    func toggleIdentity(_ id: String) { if collapsedIdentities.contains(id) { collapsedIdentities.remove(id) } else { collapsedIdentities.insert(id) } }

    // MARK: The Azure tab's scope tree

    /// The Azure tab's eligibilities for one tenant, as the management group / subscription /
    /// resource group / resource tree the scope strings already describe. Built from the filtered
    /// rows, so a search narrows the tree rather than sitting beside it.
    func azureTree(for tenantKey: TenantKey) -> [ScopeNode] {
        azureTree(from: roles(for: tenantKey, tab: .azure))
    }

    /// The same tree over a subset of the tab's roles: the main list and the Rarely used group each get their own.
    func azureTree(from roles: [EligibleRole]) -> [ScopeNode] {
        ScopeTree.build(roles)
    }

    /// A scope node's collapsed state is per tenant: the same scope can be reached by two accounts.
    static func scopeNodeKey(_ tenantKey: TenantKey, _ node: ScopeNode) -> String {
        "\(tenantKey.identityId)|\(tenantKey.tenantId)|\(node.scope)"
    }

    /// While a search is running every match stays visible in its place in the tree, so a closed
    /// node does not hide a row the user is looking at.
    func isScopeCollapsed(_ tenantKey: TenantKey, _ node: ScopeNode) -> Bool {
        !isFiltering && collapsedScopes.contains(Self.scopeNodeKey(tenantKey, node))
    }

    func toggleScope(_ tenantKey: TenantKey, _ node: ScopeNode) {
        let key = Self.scopeNodeKey(tenantKey, node)
        if collapsedScopes.contains(key) { collapsedScopes.remove(key) } else { collapsedScopes.insert(key) }
    }

    // MARK: Search

    var isFiltering: Bool { PanelFilter.isActive(searchQuery) }

    private func matchesFilter(_ role: EligibleRole) -> Bool {
        guard isFiltering else { return true }
        let tenantName = tenant(role.key.tenantKey)?.displayName ?? role.key.tenantId
        let upn = identity(role.key.identityId)?.upn ?? ""
        return PanelFilter.matches(query: searchQuery, role: role, tenantName: tenantName, upn: upn)
    }

    // MARK: Visibility

    func roles(for tenantKey: TenantKey, tab: PanelTab) -> [EligibleRole] {
        let kinds = Self.kinds(for: tab)
        return roles(for: tenantKey).filter { kinds.contains($0.key.scope.kind) && matchesFilter($0) }
    }

    /// While filtering, only tenants with a matching row in the current tab; otherwise all of them.
    func visibleTenants(for identityId: String) -> [TenantContext] {
        let all = tenants(for: identityId).filter { scopeTenant == nil || $0.id == scopeTenant }
        guard isFiltering else { return all }
        return all.filter { !roles(for: $0.id, tab: panelTab).isEmpty }
    }

    var visibleIdentities: [Identity] {
        guard isFiltering || scopeTenant != nil else { return identities }
        return identities.filter { !visibleTenants(for: $0.id).isEmpty }
    }

    // MARK: Keyboard navigation

    /// The role rows as the list draws them, top to bottom: what the arrow keys walk.
    var navigableRoles: [RoleKey] {
        // Home, a profile and the access packages draw no role rows; a tenant view draws its rows
        // whatever the sidebar says about the account being collapsed.
        switch panelContent {
        case .roleList, .tenant: break
        default: return []
        }
        return visibleIdentities.filter { scopeTenant != nil || !collapsedIdentities.contains($0.id) }.flatMap { identity -> [RoleKey] in
            let tenants = visibleTenants(for: identity.id)
            // A sole tenant is folded into the account row and has no collapse state of its own.
            return tenants.filter { tenants.count == 1 || !collapsedTenants.contains($0.id) }.flatMap { tenant -> [RoleKey] in
                listRows(for: tenant.id)
            }
        }
    }

    /// Search reveals every match without changing the saved disclosure choices.
    func isCategoryCollapsed(_ tab: PanelTab, in tenant: TenantKey) -> Bool {
        panelTab == .all && !isFiltering && settings.collapsedCategories[tenant]?.contains(tab) == true
    }

    func toggleCategory(_ tab: PanelTab, in tenant: TenantKey) {
        guard panelTab == .all, tab != .all, !isFiltering else { return }
        var collapsed = settings.collapsedCategories[tenant] ?? []
        if !collapsed.insert(tab).inserted { collapsed.remove(tab) }
        settings.collapsedCategories[tenant] = collapsed.isEmpty ? nil : collapsed
        if let highlightedRole, highlightedRole.tenantKey == tenant,
           Self.kinds(for: tab).contains(highlightedRole.scope.kind) {
            self.highlightedRole = nil
        }
    }

    /// The view and keyboard navigation share category order and disclosure state.
    func listRows(for tenantKey: TenantKey) -> [RoleKey] {
        let tabs = panelTab == .all ? PanelTab.categories : [panelTab]
        return tabs.flatMap { tab -> [RoleKey] in
            guard !isCategoryCollapsed(tab, in: tenantKey) else { return [] }
            let (main, rare) = foldedRoles(for: tenantKey, tab: tab)
            // A collapsed Rarely used group hides its rows from keyboard movement and from Select all.
            let shown = main + (isRarelyUsedExpanded(tab, in: tenantKey) ? rare : [])
            guard tab == .azure else { return shown.map(\.key) }
            return [main, isRarelyUsedExpanded(tab, in: tenantKey) ? rare : []].flatMap { group in
                ScopeTree.flatten(azureTree(from: group), isCollapsed: { isScopeCollapsed(tenantKey, $0) }).compactMap { $0.role?.key }
            }
        }
    }

    /// The All tab mixes kinds, so a group row says which of its two accesses it is.
    func groupCaption(_ key: RoleKey) -> String? {
        guard case .group(_, let access) = key.scope else { return nil }
        return access == .owner ? "Group ownership" : "Group membership"
    }

    /// Moves the highlight by one row. Stepping up off the first row clears it: back to the filter.
    func moveHighlight(_ step: Int) {
        let keys = navigableRoles
        guard let current = highlightedRole.flatMap({ keys.firstIndex(of: $0) }) else {
            highlightedRole = step > 0 ? keys.first : nil
            return
        }
        let next = current + step
        highlightedRole = next < 0 ? nil : keys[min(next, keys.count - 1)]
    }

    /// What Return activates: the highlighted row, or the top match once something was typed (on
    /// the unfiltered list it would be whichever role happens to be first). Nil when that row has
    /// no Activate button of its own.
    var returnTarget: RoleKey? {
        guard !selectMode else { return nil }
        let offersActivate = { (key: RoleKey) in self.assignment(for: key) == nil && self.canActivate(key) }
        let keys = navigableRoles
        if let highlightedRole, keys.contains(highlightedRole) { return offersActivate(highlightedRole) ? highlightedRole : nil }
        return isFiltering ? keys.first(where: offersActivate) : nil
    }

    /// The deactivation progress that belongs to this instance's row; a sibling of the same role shows none.
    func deactivationPhase(for a: ActiveAssignment) -> DeactivationPhase? {
        guard let phase = deactivationProgress[a.roleKey] else { return nil }
        if let target = deactivationTargets[a.roleKey], target != a.id { return nil }
        return phase
    }

    // MARK: Summary

    /// Name for the summary row; before the eligible list has loaded only the key is known.
    func summaryName(for key: RoleKey) -> String {
        if let r = role(for: key) { return r.displayName }
        switch key.scope {
        case .entraDirectory(let id, _): return id
        case .azureResource(let scope, let id): return "\(id.components(separatedBy: "/").last ?? id) @ \(scope)"
        case .group(let gid, let access): return "\(gid) (\(access == .owner ? "owner" : "member"))"
        case .appRole(let sp, let id): return "\(id) @ \(sp)"
        }
    }

    /// Active assignments of `tab`'s kinds, for the tab labels' counts.
    func activeCount(for tab: PanelTab) -> Int {
        let kinds = Self.kinds(for: tab)
        return active.values.count { $0.status == .active && kinds.contains($0.roleKey.scope.kind) }
    }

    /// Home's "Active now" lists every kind; a tenant's list follows its tab.
    var activeAssignmentsOrdered: [ActiveAssignment] { activeAssignments(in: nil) }

    var activeRowsOrdered: [ActiveAssignment] { activeRows(in: nil) }

    /// Summary order. nil means all tenants and every kind (Home has no tabs); a tenant's list
    /// holds the selected tab's kinds only.
    func activeAssignments(in tenant: TenantKey?) -> [ActiveAssignment] {
        summaryOrdered(active.values, in: tenant)
    }

    /// The ordered active list, then assignments deactivated moments ago so their row can show
    /// the confirmation before it leaves.
    func activeRows(in tenant: TenantKey?) -> [ActiveAssignment] {
        let items = activeAssignments(in: tenant)
        // An Extend deactivates first: its row stays while the form under it is still running.
        let extending = activationSessions.values.compactMap { $0.running ? $0.extending : nil }
        let lingering = (Array(recentlyDeactivated.values) + extending).filter { a in !items.contains { $0.id == a.id } }
        return items + summaryOrdered(lingering, in: tenant)
    }

    /// Keeps `assignment`'s row in "Active now" for a moment after its deactivation succeeded.
    /// Held by the model, not the view: the section may not exist yet when the row is retained,
    /// and a view task hung off a conditional section never runs inside the panel's lazy stack.
    func retainDeactivatedRow(_ assignment: ActiveAssignment) {
        let key = assignment.roleKey
        recentlyDeactivated[key] = assignment
        Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(3))
            guard let self, self.recentlyDeactivated[key] == assignment else { return }
            self.recentlyDeactivated[key] = nil
            // The confirmation has been shown; left set, every reopened panel would replay it.
            if self.deactivationProgress[key] == .succeeded { self.deactivationProgress[key] = nil }
        }
    }

    /// Whether a freshly read assignment is the one deactivated here: the same schedule, or one that
    /// began before the deactivation. A read started earlier, or served by a replica that has not
    /// caught up, still lists it, and would re-arm its expiry notifications. The record counts for
    /// five minutes only: past that the service is believed, so a deactivation that did not take, or
    /// an activation made elsewhere while this clock ran fast, cannot stay hidden.
    nonisolated static func isStaleRead(_ a: ActiveAssignment, deactivated: (assignment: ActiveAssignment, at: Date)?, now: Date = .now) -> Bool {
        guard let deactivated, now.timeIntervalSince(deactivated.at) < 300 else { return false }
        if let id = a.scheduleId, id == deactivated.assignment.scheduleId { return true }
        // A different schedule is a sibling instance, not the one that was ended.
        if a.scheduleId != nil, deactivated.assignment.scheduleId != nil { return false }
        return a.startDateTime <= deactivated.at
    }

    private func summaryOrdered(_ assignments: some Sequence<ActiveAssignment>, in tenant: TenantKey?) -> [ActiveAssignment] {
        let kinds = Self.kinds(for: tenant == nil ? .all : panelTab)
        let ordered = ActiveSummary.order(assignments.filter {
            (tenant == nil || $0.roleKey.tenantKey == tenant) && kinds.contains($0.roleKey.scope.kind)
        })
        guard isFiltering else { return ordered }
        return ordered.filter { a in
            if let r = role(for: a.roleKey) { return matchesFilter(r) }
            return PanelFilter.matches(query: searchQuery, text: summaryName(for: a.roleKey))
        }
    }

    // MARK: Selection

    var selectionCount: Int { selection.count }

    /// Per-kind counts of the bulk selection, for the cross-tab hint in the bulk bar.
    var selectionBreakdown: (entra: Int, azure: Int, groups: Int, apps: Int) {
        var entra = 0, azure = 0, groups = 0, apps = 0
        for key in selection {
            switch key.scope.kind {
            case .entraDirectory: entra += 1
            case .appRole: apps += 1
            case .azureResource: azure += 1
            case .group: groups += 1
            }
        }
        return (entra, azure, groups, apps)
    }

    /// Noun for the bulk bar: roles and groups can be selected together across tabs.
    var selectionNoun: String {
        let kinds = Set(selection.map(\.scope.kind))
        if kinds.isEmpty || kinds == [.group] { return kinds.isEmpty ? "role" : "group" }
        return kinds.contains(.group) ? "item" : "role"
    }

    func toggleSelection(_ key: RoleKey) {
        guard canActivate(key) else { return }
        if selection.contains(key) { selection.remove(key) } else { selection.insert(key) }
    }

    /// Where a scope node's checkbox stands: nothing under it chosen, some of it, or all of it.
    enum SubtreeSelection { case none, some, all }

    /// The roles a scope node's checkbox acts on: everything at or below it that can be chosen.
    /// A view-only role is not something the checkbox can take, so it is left out of both the
    /// count and the toggle.
    func subtreeKeys(_ node: ScopeNode) -> [RoleKey] {
        node.allRoles.map(\.key).filter(canSelect)
    }

    /// Whether a role's own checkbox would be enabled. An active, scheduled or pending role can be
    /// chosen too, so it can be saved to a profile; a bulk activation skips it (`selectionToActivate`).
    func canSelect(_ key: RoleKey) -> Bool { canActivate(key) }

    /// The part of the selection a bulk activation acts on: roles already active, scheduled or
    /// awaiting approval are skipped. A failed one is tried again.
    var selectionToActivate: [RoleKey] {
        selection.filter { key in
            guard let assignment = assignment(for: key) else { return true }
            if case .failed = assignment.status { return true }
            return false
        }.sorted { "\($0)" < "\($1)" }
    }

    func subtreeState(_ node: ScopeNode) -> SubtreeSelection {
        let keys = subtreeKeys(node)
        guard !keys.isEmpty else { return .none }
        let chosen = keys.count { selection.contains($0) }
        if chosen == 0 { return .none }
        return chosen == keys.count ? .all : .some
    }

    /// "Select every eligibility under this scope", and pressing it again lets them all go. A
    /// partly chosen subtree fills up rather than emptying: the checkbox is offering the rest.
    /// Returns how many keys the press added or removed, for the confirmation the row shows.
    @discardableResult
    func toggleSubtree(_ node: ScopeNode) -> Int {
        let keys = subtreeKeys(node)
        guard !keys.isEmpty else { return 0 }
        if subtreeState(node) == .all {
            let removed = keys.count { selection.contains($0) }
            selection.subtract(keys)
            return removed
        }
        let added = keys.count { !selection.contains($0) }
        selection.formUnion(keys)
        return added
    }
}

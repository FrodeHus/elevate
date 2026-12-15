import Foundation
import ElevateCore

@MainActor
extension AppModel {
    // MARK: Tabs and collapse state

    /// The list the panel shows; the bulk selection survives switching so a profile can span tabs.
    /// Each tenant's own view remembers its kind; All tenants has a preference of its own.
    var panelTab: PanelTab {
        get { scopeTenant.map { settings.tenantTabs[$0] ?? .all } ?? settings.panelTab }
        set {
            if let scopeTenant { settings.tenantTabs[scopeTenant] = newValue == .all ? nil : newValue } else { settings.panelTab = newValue }
            // The subscription picker exists on Azure only; a filter with no control must not linger.
            if newValue != .azure { subscriptionFilter = nil }
            highlightedRole = nil
        }
    }

    /// Back to everything in the current place: both All values, all subscriptions, no query.
    func resetFilters() {
        panelTab = .all
        statusFilter = .all
        subscriptionFilter = nil
        searchQuery = ""
    }

    /// Something other than place and kind is narrowing the list, so an empty tenant is hidden
    /// and an empty list offers the reset.
    var isNarrowing: Bool { isFiltering || statusFilter != .all || subscriptionFilter != nil }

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
    static func scopeNodeKey(_ tenantKey: TenantKey, _ node: ScopeNode) -> String { scopeNodeKey(tenantKey, scope: node.scope) }
    static func scopeNodeKey(_ tenantKey: TenantKey, scope: String) -> String {
        "\(tenantKey.identityId)|\(tenantKey.tenantId)|\(scope.lowercased())"
    }

    /// A query or a chosen subscription shows every match in its place in the tree, without
    /// touching what the user opened or closed by hand.
    var revealsBranches: Bool { isFiltering || subscriptionFilter != nil }

    /// The user's own choice first, shared by All and Azure; otherwise the default for the tenant's size.
    func isScopeCollapsed(_ tenantKey: TenantKey, _ node: ScopeNode) -> Bool {
        guard !revealsBranches else { return false }
        let key = Self.scopeNodeKey(tenantKey, node)
        if let chosen = settings.scopeExpansion[key] { return !chosen }
        if let latched = scopeDefaults[key] { return !latched }
        return !defaultExpanded(tenantKey, scope: node.scope, kind: node.kind)
    }

    func toggleScope(_ tenantKey: TenantKey, _ node: ScopeNode) {
        // What a search or a picked subscription opened is temporary; it is not a choice to save.
        guard !revealsBranches else { return }
        settings.scopeExpansion[Self.scopeNodeKey(tenantKey, node)] = isScopeCollapsed(tenantKey, node)
    }

    /// First sight of a tenant: up to three subscriptions are all open; with more, only those that
    /// hold an active assignment. Counted over the whole inventory, whatever is filtered.
    func defaultExpanded(_ tenantKey: TenantKey, scope: String, kind: ArmScopeKind) -> Bool {
        guard kind == .subscription else { return true }
        guard subscriptions(for: tenantKey).count > 3 else { return true }
        return active.values.contains { a in
            guard a.status == .active, a.roleKey.tenantKey == tenantKey, case .azureResource(let held, _) = a.roleKey.scope else { return false }
            return ArmScope.isAtOrUnder(held, ancestor: scope)
        }
    }

    /// Fixes the defaults for subscriptions seen for the first time, once the tenant has been read.
    func latchScopeDefaults(_ tenantKey: TenantKey) {
        for s in subscriptions(for: tenantKey) {
            let key = Self.scopeNodeKey(tenantKey, scope: s.choice.scope)
            if scopeDefaults[key] == nil { scopeDefaults[key] = defaultExpanded(tenantKey, scope: s.choice.scope, kind: .subscription) }
        }
    }

    // MARK: Subscriptions

    /// The tenant's subscriptions, from every Azure eligibility and assignment whatever the
    /// filters say: the picker's choices and the measure for the expansion defaults.
    func subscriptions(for tenantKey: TenantKey) -> [SubscriptionInfo] {
        var found: [String: SubscriptionInfo] = [:]
        for role in catalogue(for: tenantKey) {
            guard case .azureResource(let scope, _) = role.key.scope,
                  let segment = ArmScope.segments(scope).first(where: { $0.kind == .subscription }) else { continue }
            let id = segment.scope.lowercased()
            // A caption names the role's own scope, so only a role on the subscription itself knows its name.
            let name = scope.lowercased() == id ? ArmScope.displayName(detail: role.detail) : nil
            if found[id] == nil || (found[id]?.name == nil && name != nil) {
                found[id] = SubscriptionInfo(choice: SubscriptionChoice(tenant: tenantKey, scope: id), subscriptionId: segment.name, name: name)
            }
        }
        return found.values.sorted { ($0.title.lowercased(), $0.subscriptionId) < ($1.title.lowercased(), $1.subscriptionId) }
    }

    /// The picker's choices for the current place: one tenant's, or every visible tenant's in list order.
    var subscriptionChoices: [(tenant: TenantContext, subscriptions: [SubscriptionInfo])] {
        let tenants = scopeTenant.flatMap { tenant($0) }.map { [$0] } ?? identities.flatMap { self.tenants(for: $0.id) }
        return tenants.map { ($0, subscriptions(for: $0.id)) }.filter { !$0.1.isEmpty }
    }

    /// What tells two subscriptions with one name apart: the end of the id, or all of it when the ends match too.
    static func subscriptionLabels(_ subscriptions: [SubscriptionInfo]) -> [SubscriptionChoice: String] {
        var labels: [SubscriptionChoice: String] = [:]
        for same in Dictionary(grouping: subscriptions, by: { $0.title.lowercased() }).values {
            let ends = Dictionary(grouping: same, by: { $0.subscriptionId.suffix(8).lowercased() })
            for s in same {
                guard same.count > 1, s.name != nil else { labels[s.choice] = s.title; continue }
                let short = ends[s.subscriptionId.suffix(8).lowercased()]?.count == 1
                labels[s.choice] = "\(s.title) · \(short ? String(s.subscriptionId.suffix(8)) : s.subscriptionId)"
            }
        }
        return labels
    }

    /// The name of the subscription a role's scope sits in, when some row told us one.
    func subscriptionName(for key: RoleKey) -> String? {
        guard case .azureResource(let scope, _) = key.scope,
              let segment = ArmScope.segments(scope).first(where: { $0.kind == .subscription }) else { return nil }
        return subscriptions(for: key.tenantKey).first { $0.choice.scope == segment.scope.lowercased() }?.name
    }

    // MARK: Search

    var isFiltering: Bool { PanelFilter.isActive(searchQuery) }

    /// The query against everything the row shows: the role, its account and tenant, the whole
    /// scope path, the subscription a child scope sits in, and an assignment's source group.
    private func matchesFilter(_ role: EligibleRole, subscriptionNames: [String: String]) -> Bool {
        guard isFiltering else { return true }
        let tenantName = tenant(role.key.tenantKey)?.displayName ?? role.key.tenantId
        let upn = identity(role.key.identityId)?.upn ?? ""
        var extra: [String] = []
        if case .azureResource(let scope, _) = role.key.scope,
           let segment = ArmScope.segments(scope).first(where: { $0.kind == .subscription }),
           let name = subscriptionNames[segment.scope.lowercased()] { extra.append(name) }
        for a in active.instances(for: role.key) {
            if case .group(let group?) = a.source { extra.append(group) }
            if let caption = a.scopeCaption { extra.append(caption) }
        }
        return PanelFilter.matches(query: searchQuery, role: role, tenantName: tenantName, upn: upn, extra: extra)
    }

    private func subscriptionNames(for tenantKey: TenantKey) -> [String: String] {
        guard isFiltering else { return [:] }
        return Dictionary(subscriptions(for: tenantKey).compactMap { s in s.name.map { (s.choice.scope, $0) } }, uniquingKeysWith: { a, _ in a })
    }

    // MARK: Rows

    /// The tenant's eligibilities, then a stand-in for each entitlement known only from an
    /// assignment: active through another path, or active while the catalogue is empty.
    func catalogue(for tenantKey: TenantKey) -> [EligibleRole] {
        let eligible = roles(for: tenantKey)
        var known = Set(eligible.map(\.key))
        let activeOnly = ActiveSummary.order(active.values.filter { $0.roleKey.tenantKey == tenantKey })
            .filter { known.insert($0.roleKey).inserted }
            .map { standIn(for: $0) }
        return eligible + activeOnly.sorted { $0.displayName < $1.displayName }
    }

    /// A role row for an assignment with no eligibility loaded, from what the assignment itself says.
    func standIn(for a: ActiveAssignment) -> EligibleRole {
        EligibleRole(key: a.roleKey, displayName: summaryName(for: a.roleKey), detail: a.scopeCaption, source: .discovered,
                     policy: .manualDefault, isPrivileged: PrivilegedRoles.isKnownPrivileged(a.roleKey.scope))
    }

    /// The assignment instances a role's row gives way to under the current Status: all of them,
    /// or only the active ones.
    func rowAssignments(_ key: RoleKey) -> [ActiveAssignment] {
        let all = active.instances(for: key)
        let ordered = ActiveSummary.order(all)
        // A failed attempt is not in the summary order; it still has its row.
        let shown = ordered + all.filter { a in !ordered.contains { $0.id == a.id } }
        return statusFilter == .active ? shown.filter { $0.status == .active } : shown
    }

    /// One line per instance in the eligibility's place, or the eligibility itself.
    func rows(for role: EligibleRole) -> [BrowseRow] {
        let instances = rowAssignments(role.key)
        return instances.isEmpty ? [BrowseRow(role: role, assignment: nil)] : instances.map { BrowseRow(role: role, assignment: $0) }
    }

    func browseRows(for tenantKey: TenantKey, tab: PanelTab) -> [BrowseRow] { roles(for: tenantKey, tab: tab).flatMap(rows(for:)) }

    /// Lines and active lines among `roles`, counted before anything is collapsed.
    func rowCounts(_ roles: [EligibleRole]) -> (rows: Int, active: Int) {
        roles.reduce(into: (0, 0)) { total, role in
            let instances = rowAssignments(role.key)
            total.0 += max(instances.count, 1)
            total.1 += instances.count { $0.status == .active }
        }
    }

    private func matchesStatus(_ key: RoleKey) -> Bool {
        switch statusFilter {
        case .all: return true
        case .active: return active.instances(for: key).contains { $0.status == .active }
        // Nothing current and nothing on its way; a failed attempt leaves the role eligible.
        case .eligible:
            return !inFlight.contains(key) && active.instances(for: key).allSatisfy { if case .failed = $0.status { true } else { false } }
        }
    }

    private func matchesSubscription(_ key: RoleKey) -> Bool {
        guard let chosen = subscriptionFilter else { return true }
        // A management group assignment is not in any subscription, whatever it reaches.
        guard key.tenantKey == chosen.tenant, case .azureResource(let scope, _) = key.scope else { return false }
        return ArmScope.isAtOrUnder(scope, ancestor: chosen.scope)
    }

    // MARK: Visibility

    /// Place, kind, status, subscription and query, all at once.
    func roles(for tenantKey: TenantKey, tab: PanelTab) -> [EligibleRole] {
        let kinds = Self.kinds(for: tab)
        let names = subscriptionNames(for: tenantKey)
        return catalogue(for: tenantKey).filter {
            kinds.contains($0.key.scope.kind) && matchesStatus($0.key) && matchesSubscription($0.key) && matchesFilter($0, subscriptionNames: names)
        }
    }

    /// While something narrows the list, only tenants with a matching row in the current tab; otherwise all of them.
    func visibleTenants(for identityId: String) -> [TenantContext] {
        let all = tenants(for: identityId).filter { scopeTenant == nil || $0.id == scopeTenant }
        guard isNarrowing else { return all }
        return all.filter { !roles(for: $0.id, tab: panelTab).isEmpty }
    }

    var visibleIdentities: [Identity] {
        guard isNarrowing || scopeTenant != nil else { return identities }
        return identities.filter { !visibleTenants(for: $0.id).isEmpty }
    }

    /// Every tenant the list draws, in order: one combined account and tenant heading each.
    var listTenants: [TenantContext] { visibleIdentities.flatMap { visibleTenants(for: $0.id) } }

    /// Lines in the current place under the current filters.
    var browseRowCount: Int { listTenants.reduce(0) { $0 + rowCounts(roles(for: $1.id, tab: panelTab)).rows } }

    // MARK: Keyboard navigation

    /// The role rows as the list draws them, top to bottom: what the arrow keys walk.
    var navigableRoles: [RoleKey] {
        // Home, a profile and the access packages draw no role rows; a tenant view draws its rows
        // whatever the sidebar says about the account being collapsed.
        switch panelContent {
        case .roleList, .tenant: break
        default: return []
        }
        return listTenants.filter { scopeTenant != nil || isNarrowing || !collapsedTenants.contains($0.id) }.flatMap { listRows(for: $0.id) }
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
        if let name = active.instances(for: key).lazy.compactMap(\.roleName).first { return name }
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

    /// Whether an assignment's row survives the search: the same fields a browse row is matched on.
    func matchesQuery(_ a: ActiveAssignment) -> Bool {
        guard isFiltering else { return true }
        return matchesFilter(role(for: a.roleKey) ?? standIn(for: a), subscriptionNames: subscriptionNames(for: a.roleKey.tenantKey))
    }

    /// Active access: the instances in effect now, by account and tenant in list order, soonest
    /// to end first. A row deactivated a moment ago stays long enough to say so.
    var activeAccessGroups: [(tenant: TenantKey, rows: [ActiveAssignment])] {
        let current = active.values.filter { $0.status == .active }
        let extending = activationSessions.values.compactMap { $0.running ? $0.extending : nil }
        let lingering = (Array(recentlyDeactivated.values) + extending).filter { a in !current.contains { $0.id == a.id } }
        let rows = (ActiveSummary.order(current) + ActiveSummary.order(lingering)).filter(matchesQuery)
        let order = identities.flatMap { tenants(for: $0.id).map(\.id) }
        let grouped = Dictionary(grouping: rows, by: \.roleKey.tenantKey)
        let known = order.compactMap { key in grouped[key].map { (tenant: key, rows: $0) } }
        // A tenant no longer tracked still shows what is active in it.
        let unknown = grouped.keys.filter { !order.contains($0) }.sorted { "\($0)" < "\($1)" }.map { (tenant: $0, rows: grouped[$0]!) }
        return known + unknown
    }

    /// Requests on their way: scheduled, awaiting approval, provisioning. Listed apart from what is active.
    var requestRows: [ActiveAssignment] {
        ActiveSummary.order(active.values.filter { $0.status != .active }).filter(matchesQuery)
    }

    /// Instances in effect now; requests, schedules and failures are not access.
    func activeNowCount(in tenant: TenantKey? = nil) -> Int {
        active.values.count { $0.status == .active && !$0.hasLapsed(at: .now) && (tenant == nil || $0.roleKey.tenantKey == tenant) }
    }

    private func summaryOrdered(_ assignments: some Sequence<ActiveAssignment>, in tenant: TenantKey?) -> [ActiveAssignment] {
        let kinds = Self.kinds(for: tenant == nil ? .all : panelTab)
        let ordered = ActiveSummary.order(assignments.filter {
            (tenant == nil || $0.roleKey.tenantKey == tenant) && kinds.contains($0.roleKey.scope.kind)
        })
        return ordered.filter(matchesQuery)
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

    /// A checked role can always be let go, even one that has since become unavailable.
    func toggleSelection(_ key: RoleKey) {
        if selection.remove(key) == nil, canSelect(key) { selection.insert(key) }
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
    /// Only a real eligibility counts: an assignment with none behind it (active-only, permanent)
    /// is not something a profile could activate again.
    func canSelect(_ key: RoleKey) -> Bool { canActivate(key) && role(for: key) != nil }

    /// Where a checked role stands: what saving and activating would each do with it.
    func selectionState(_ key: RoleKey) -> SelectionState {
        guard canSelect(key) else { return .unavailable }
        guard let assignment = assignment(for: key) else { return .ready }
        return switch assignment.status {
        case .active: .active
        case .scheduled: .scheduled
        case .pendingApproval: .pendingApproval
        case .pendingProvisioning: .provisioning
        case .failed: .retry
        }
    }

    /// What Save as profile takes: every checked role, in a stable order. Blocked (`selectionBlocked`)
    /// while one of them no longer resolves to an eligibility.
    var selectionToSave: [RoleKey] { selection.sorted { "\($0)" < "\($1)" } }

    /// A checked role no longer resolves to an eligibility: neither action runs until it is removed.
    var selectionBlocked: Bool { selection.contains { !canSelect($0) } }

    /// The checked roles as the review page lists them: per tenant in sidebar order, roles in list order.
    var reviewGroups: [(tenant: TenantKey, keys: [RoleKey])] {
        let byTenant = Dictionary(grouping: selection, by: \.tenantKey)
        let known = state.tenants.map(\.id).filter { byTenant[$0] != nil }
        let gone = byTenant.keys.filter { !known.contains($0) }.sorted { "\($0)" < "\($1)" }
        return (known + gone).map { tenant in
            let order = roles(for: tenant).map(\.key)
            let keys = byTenant[tenant]!.sorted {
                let (a, b) = (order.firstIndex(of: $0) ?? .max, order.firstIndex(of: $1) ?? .max)
                return a == b ? "\($0)" < "\($1)" : a < b
            }
            return (tenant, keys)
        }
    }

    /// The part of the selection a bulk activation acts on: roles already active, scheduled or
    /// awaiting approval are skipped. A failed one is tried again.
    var selectionToActivate: [RoleKey] {
        selectionBlocked ? [] : selection.filter { selectionState($0).activates }.sorted { "\($0)" < "\($1)" }
    }

    /// What the bulk bar counts: checked, checked but not listed under the search and filters, and
    /// what a bulk activation acts on.
    var selectionSummary: SelectionSummary {
        let listed = Set(listTenants.flatMap { roles(for: $0.id, tab: panelTab) }.map(\.key))
        let states = selection.map(selectionState)
        return SelectionSummary(
            selected: selection.count, hidden: selection.count { !listed.contains($0) }, ready: states.count { $0.activates },
            active: states.count { $0 == .active },
            waiting: states.count { $0 == .scheduled || $0 == .pendingApproval || $0 == .provisioning },
            unavailable: states.count { $0 == .unavailable },
            elsewhere: scopeTenant.map { scoped in selection.count { $0.tenantKey != scoped } } ?? 0)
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

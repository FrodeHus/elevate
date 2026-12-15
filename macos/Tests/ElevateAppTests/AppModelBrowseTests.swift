import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// The plan's acceptance fixture: two accounts, two tenants, two subscriptions, and one
/// entitlement active twice. All rows are synthetic and the clock is fixed.
@MainActor
struct AppModelBrowseTests {
    static let t0 = Date(timeIntervalSince1970: 1_800_000_000)
    static let p = "/subscriptions/pppppppp-0000-0000-0000-000000000001"
    static let d = "/subscriptions/dddddddd-0000-0000-0000-000000000002"
    static let sec = "/subscriptions/ssssssss-0000-0000-0000-000000000003"
    static let at1 = TenantKey(identityId: "A", tenantId: "T1")
    static let bt1 = TenantKey(identityId: "B", tenantId: "T1")
    static let at2 = TenantKey(identityId: "A", tenantId: "T2")

    static func owner(_ scope: String, _ tenant: TenantKey) -> RoleKey {
        RoleKey(identityId: tenant.identityId, tenantId: tenant.tenantId, scope: .azureResource(scope: scope, roleDefinitionId: "owner"))
    }
    static let globalReader = RoleKey(identityId: "A", tenantId: "T1", scope: .entraDirectory(roleDefinitionId: "global-reader", directoryScopeId: "/"))

    static func role(_ key: RoleKey, _ name: String, detail: String? = nil, mfa: Bool = false) -> EligibleRole {
        var policy = RolePolicy.manualDefault
        policy.requiresMFA = mfa
        return EligibleRole(key: key, displayName: name, detail: detail, source: .discovered, policy: policy)
    }

    static func active(_ key: RoleKey, schedule: String, minutes: Double, source: AssignmentSource, caption: String) -> ActiveAssignment {
        ActiveAssignment(roleKey: key, assignmentId: "i-\(schedule)", startDateTime: t0.addingTimeInterval(-600),
                         endDateTime: Date.now.addingTimeInterval(minutes * 60), status: .active, scheduleId: schedule,
                         source: source, roleName: "Owner", scopeCaption: caption)
    }

    func fixture() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity("A"), Sample.identity("B")]
        state.tenants = [Sample.tenant(identityId: "A", tenantId: "T1", name: "Contoso"),
                         Sample.tenant(identityId: "A", tenantId: "T2", name: "Fabrikam"),
                         Sample.tenant(identityId: "B", tenantId: "T1", name: "Contoso")]
        let model = await makeModel(state: state)
        model.roles[Self.at1] = [Self.role(Self.owner(Self.p, Self.at1), "Owner", detail: "Production · subscription"),
                                 Self.role(Self.owner(Self.d, Self.at1), "Owner", detail: "Development · subscription"),
                                 Self.role(Self.globalReader, "Global Reader", mfa: true)]
        let direct = Self.active(Self.owner(Self.p, Self.at1), schedule: "s-direct", minutes: 42, source: .direct, caption: "Production · subscription")
        model.active = ActiveStore([
            direct,
            Self.active(Self.owner(Self.p, Self.at1), schedule: "s-ops", minutes: 18, source: .group("Ops"), caption: "Production · subscription"),
            Self.active(Self.owner(Self.p, Self.bt1), schedule: "s-b", minutes: 65, source: .direct, caption: "Production · subscription"),
            Self.active(Self.owner(Self.sec, Self.at2), schedule: "s-sec", minutes: 28, source: .direct, caption: "Security · subscription"),
        ])
        // A refresh hands over the first instance a second time; its eligibility is already listed.
        var again = direct
        again.assignmentId = "i-direct-again"
        model.active.upsert(again)
        model.browsing = true
        return model
    }

    private func count(_ model: AppModel, tab: PanelTab = .all, status: StatusFilter = .all) -> Int {
        model.panelTab = tab
        model.statusFilter = status
        return model.browseRowCount
    }

    @Test func totalsCountEveryInstanceOnce() async {
        let model = await fixture()
        defer { cleanup(model) }
        #expect(count(model) == 6)
        #expect(count(model, status: .active) == 4)
        #expect(count(model, status: .eligible) == 2)
        #expect(count(model, tab: .azure) == 5)
        #expect(count(model, tab: .roles) == 1)
        #expect(model.totalActiveCount == 4)
        // A/T1: four lines, two of them active.
        model.panelTab = .all
        let counts = model.rowCounts(model.roles(for: Self.at1, tab: .all))
        #expect(counts.rows == 4 && counts.active == 2)
        // The sibling instances are separate lines with their own identity and path.
        let production = model.browseRows(for: Self.at1, tab: .azure).filter { $0.role.key == Self.owner(Self.p, Self.at1) }
        #expect(production.map { $0.assignment?.source } == [.group("Ops"), .direct])
        #expect(Set(production.map(\.id)).count == 2)
    }

    @Test func searchUnderActiveFindsTheThreeProductionInstances() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.statusFilter = .active
        model.searchQuery = "Production"
        #expect(model.browseRowCount == 3)
        #expect(model.activeAccessGroups.flatMap(\.rows).count == 3)
        // The sidebar's total does not follow the search.
        #expect(model.totalActiveCount == 4)
    }

    @Test func activeAccessGroupsByAccountAndTenantAndKeepsRequestsApart() async {
        let model = await fixture()
        defer { cleanup(model) }
        let pending = ActiveAssignment(roleKey: Self.globalReader, assignmentId: "req", startDateTime: .now, endDateTime: nil, status: .pendingApproval, activationRequestId: "req")
        model.active.upsert(pending)
        #expect(model.activeAccessGroups.map(\.tenant) == [Self.at1, Self.at2, Self.bt1])
        #expect(model.activeAccessGroups.map(\.rows.count) == [2, 1, 1])
        // Soonest to end first.
        #expect(model.activeAccessGroups[0].rows.map(\.scheduleId) == ["s-ops", "s-direct"])
        #expect(model.requestRows.map(\.id) == [pending.id])
        #expect(model.totalActiveCount == 4)
        #expect(model.sidebarMark(for: Self.at1) == .active(2))
    }

    @Test func oneTenantsStatusAndSubscriptionFiltersIntersect() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.select(.tenant(Self.at1))
        #expect(model.panelTab == .all)
        #expect(model.rowCounts(model.roles(for: Self.at1, tab: .roles)).rows == 1)
        #expect(model.rowCounts(model.roles(for: Self.at1, tab: .azure)).rows == 3)
        let tree = model.azureTree(from: model.roles(for: Self.at1, tab: .azure))
        #expect(tree.map(\.title) == ["Development", "Production"])
        #expect(tree.map { model.rowCounts($0.allRoles).active } == [0, 2])

        model.panelTab = .azure
        let allIds = model.browseRows(for: Self.at1, tab: .azure).map(\.id)
        #expect(allIds.count == 3)
        let production = try! #require(model.subscriptions(for: Self.at1).first { $0.name == "Production" })
        model.subscriptionFilter = production.choice
        model.statusFilter = .active
        #expect(model.browseRowCount == 2)
        model.statusFilter = .eligible
        #expect(model.browseRowCount == 0)
        #expect(model.listTenants.isEmpty)        // nothing to list: the view offers the reset

        // Leaving Azure drops the subscription; Status stays.
        model.panelTab = .all
        #expect(model.subscriptionFilter == nil)
        #expect(model.statusFilter == .eligible)
        #expect(model.browseRows(for: Self.at1, tab: .all).map(\.role.displayName).sorted() == ["Global Reader", "Owner"])
        #expect(model.browseRows(for: Self.at1, tab: .all).allSatisfy { $0.assignment == nil })

        // Another account's tenant never inherits the subscription.
        model.panelTab = .azure
        model.subscriptionFilter = production.choice
        model.select(.tenant(Self.bt1))
        #expect(model.subscriptionFilter == nil)

        model.select(.tenant(Self.at1))
        model.subscriptionFilter = production.choice
        model.searchQuery = "nothing matches this"
        model.resetFilters()
        #expect(model.panelTab == .all && model.statusFilter == .all && model.subscriptionFilter == nil && model.searchQuery.isEmpty)
        #expect(model.browseRowCount == 4)
    }

    @Test func allAndAzureListTheSameAzureRowsAndScopesStayWhereTheyAre() async {
        let model = await fixture()
        defer { cleanup(model) }
        let rg = Self.p + "/resourceGroups/RG-Networking"
        let mg = "/providers/Microsoft.Management/managementGroups/platform"
        // A second subscription with the same display name.
        let twin = "/subscriptions/tttttttt-0000-0000-0000-000000000009"
        func key(_ scope: String, _ definition: String) -> RoleKey { RoleKey(identityId: "A", tenantId: "T1", scope: .azureResource(scope: scope, roleDefinitionId: definition)) }
        model.roles[Self.at1]! += [Self.role(key(rg, "reader"), "Reader", detail: "RG-Networking · resource group"),
                                   Self.role(key(mg, "reader"), "Reader", detail: "Platform · management group"),
                                   Self.role(key(twin, "reader"), "Reader", detail: "Production · subscription")]
        model.select(.tenant(Self.at1))

        let inAll = model.browseRows(for: Self.at1, tab: .all).filter { $0.role.key.scope.kind == .azureResource }.map(\.id)
        model.panelTab = .azure
        #expect(Set(model.browseRows(for: Self.at1, tab: .azure).map(\.id)) == Set(inAll))
        #expect(inAll.count == 6)

        // Two subscriptions share a name: each is its own choice, told apart on sight.
        let named = model.subscriptions(for: Self.at1).filter { $0.name == "Production" }
        #expect(named.count == 2)
        let labels = AppModel.subscriptionLabels(model.subscriptions(for: Self.at1))
        #expect(Set(named.map { labels[$0.choice]! }).count == 2)
        #expect(labels.values.contains("Development"))

        // Production holds its own rows and its child scope's, never the management group's or its twin's.
        let production = named.first { $0.choice.scope == Self.p }!
        model.subscriptionFilter = production.choice
        let under = model.browseRows(for: Self.at1, tab: .azure)
        #expect(under.count == 3)
        #expect(under.contains { $0.role.key == key(rg, "reader") })
        #expect(!under.contains { $0.role.key == key(mg, "reader") || $0.role.key == key(twin, "reader") })

        // All subscriptions lists the management group role under its own scope.
        model.subscriptionFilter = nil
        #expect(model.azureTree(from: model.roles(for: Self.at1, tab: .azure)).contains { $0.kind == .managementGroup })

        // A search on the subscription's name finds the role on the scope beneath it.
        model.searchQuery = "Production"
        #expect(model.browseRows(for: Self.at1, tab: .azure).contains { $0.role.key == key(rg, "reader") })
        model.searchQuery = "RG-Networking"
        #expect(model.browseRows(for: Self.at1, tab: .azure).map(\.role.key) == [key(rg, "reader")])
        model.searchQuery = "Ops"
        #expect(model.browseRows(for: Self.at1, tab: .azure).map(\.role.key) == [Self.owner(Self.p, Self.at1), Self.owner(Self.p, Self.at1)])
    }

    @Test func eachPlaceRemembersItsOwnKind() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.select(.allTenants)
        model.panelTab = .groups
        model.select(.tenant(Self.at1))
        #expect(model.panelTab == .all)
        model.panelTab = .azure
        model.statusFilter = .active
        model.searchQuery = "own"
        model.select(.tenant(Self.bt1))
        #expect(model.panelTab == .all)
        // Search and Status travel; the kind belongs to the place.
        #expect(model.statusFilter == .active && model.searchQuery == "own")
        model.select(.tenant(Self.at1))
        #expect(model.panelTab == .azure)
        model.select(.allTenants)
        #expect(model.panelTab == .groups)
        #expect(model.settings.tenantTabs == [Self.at1: .azure])
    }

    // MARK: Expansion defaults

    private func subscriptionsModel(_ n: Int, activeIn: Set<Int> = []) async -> (AppModel, [ScopeNode]) {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        func scope(_ i: Int) -> String { "/subscriptions/" + String(format: "%08d", i) + "-0000-0000-0000-000000000000" }
        func key(_ i: Int, _ r: String) -> RoleKey { Sample.key(.azureResource(scope: scope(i), roleDefinitionId: r)) }
        model.roles[Sample.tenantKey] = (0..<n).flatMap { i in
            [Self.role(key(i, "owner"), "Owner", detail: "Sub \(String(format: "%03d", i)) · subscription"),
             Self.role(key(i, "reader"), "Reader", detail: "Sub \(String(format: "%03d", i)) · subscription")]
        }
        model.active = ActiveStore(activeIn.map { Self.active(key($0, "owner"), schedule: "s\($0)", minutes: 30, source: .direct, caption: "x") })
        model.select(.tenant(Sample.tenantKey))
        return (model, model.azureTree(for: Sample.tenantKey))
    }

    @Test(arguments: [1, 3]) func upToThreeSubscriptionsAllStartOpen(n: Int) async {
        let (model, tree) = await subscriptionsModel(n)
        defer { cleanup(model) }
        #expect(tree.count == n)
        #expect(tree.allSatisfy { !model.isScopeCollapsed(Sample.tenantKey, $0) })
        #expect(model.listRows(for: Sample.tenantKey).count == n * 2)
    }

    @Test(arguments: [4, 10, 11, 100]) func withMoreOnlySubscriptionsHoldingActiveAccessStartOpen(n: Int) async {
        let (model, tree) = await subscriptionsModel(n, activeIn: [2])
        defer { cleanup(model) }
        #expect(tree.count == n)
        #expect(tree.filter { !model.isScopeCollapsed(Sample.tenantKey, $0) }.map(\.title) == ["Sub 002"])
        // Counts are taken before anything is collapsed; the keyboard walks only what is open.
        #expect(model.rowCounts(model.roles(for: Sample.tenantKey, tab: .azure)).rows == n * 2)
        #expect(model.listRows(for: Sample.tenantKey).count == 2)
    }

    @Test func aManualChoiceOutlivesSearchRefreshAndRestart() async {
        let (model, tree) = await subscriptionsModel(5, activeIn: [2])
        defer { cleanup(model) }
        let closed = tree[0], open = tree[2]
        model.toggleScope(Sample.tenantKey, closed)      // open a collapsed one
        model.toggleScope(Sample.tenantKey, open)        // close the active one
        #expect(!model.isScopeCollapsed(Sample.tenantKey, closed))
        #expect(model.isScopeCollapsed(Sample.tenantKey, open))

        // A search opens every match for its duration and writes nothing.
        let saved = model.settings.scopeExpansion
        model.searchQuery = "Sub"
        #expect(tree.allSatisfy { !model.isScopeCollapsed(Sample.tenantKey, $0) })
        model.toggleScope(Sample.tenantKey, tree[4])
        model.searchQuery = ""
        #expect(model.settings.scopeExpansion == saved)
        #expect(model.isScopeCollapsed(Sample.tenantKey, open) && model.isScopeCollapsed(Sample.tenantKey, tree[4]))

        // So does a picked subscription.
        model.panelTab = .azure
        model.subscriptionFilter = model.subscriptions(for: Sample.tenantKey)[4].choice
        #expect(!model.isScopeCollapsed(Sample.tenantKey, tree[4]))
        model.subscriptionFilter = nil
        #expect(model.isScopeCollapsed(Sample.tenantKey, tree[4]))

        // The inventory growing or an assignment ending does not undo the choice.
        model.active = ActiveStore()
        #expect(!model.isScopeCollapsed(Sample.tenantKey, closed))
        // Settings written by one launch are read by the next.
        let next = AppSettings(defaults: model.settings.defaults, managed: .none)
        #expect(next.scopeExpansion == saved)
    }

    @Test func aHeadingOpenByDefaultStaysOpenWhenItsAssignmentEnds() async {
        let (model, tree) = await subscriptionsModel(5, activeIn: [2])
        defer { cleanup(model) }
        model.latchScopeDefaults(Sample.tenantKey)        // what a completed refresh does
        model.active = ActiveStore()
        #expect(!model.isScopeCollapsed(Sample.tenantKey, tree[2]))
        #expect(model.isScopeCollapsed(Sample.tenantKey, tree[0]))
    }

    @Test func returnNeverActivatesARowThatIsActiveOrHidden() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.select(.tenant(Self.at1))
        model.highlightedRole = Self.owner(Self.p, Self.at1)
        #expect(model.returnTarget == nil)                 // active: its row offers no Activate
        model.highlightedRole = Self.owner(Self.d, Self.at1)
        #expect(model.returnTarget == Self.owner(Self.d, Self.at1))
        // Filtered out from under the highlight: Return does nothing rather than take a substitute.
        model.statusFilter = .active
        #expect(model.highlightedRole == nil)
        #expect(model.returnTarget == nil)
    }
}

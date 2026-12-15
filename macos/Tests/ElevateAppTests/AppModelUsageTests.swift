import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Recording role usage and the two questions drawn from it: what is rarely used, what to suggest.
@MainActor
struct AppModelUsageTests {
    private static let now = Date(timeIntervalSince1970: 1_800_000_000)
    private static let day: TimeInterval = 86_400

    private func entra(_ id: String) -> RoleKey {
        Sample.key(.entraDirectory(roleDefinitionId: id, directoryScopeId: "/"))
    }

    private func azure(_ id: String) -> RoleKey {
        Sample.key(.azureResource(scope: "/subscriptions/s1", roleDefinitionId: id))
    }

    private func seeded(_ keys: [RoleKey], http: StubHTTPClient = StubHTTPClient()) async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, http: http)
        model.usageNow = { Self.now }
        model.roles[Sample.tenantKey] = keys.map { Sample.role($0, name: "R-" + String(describing: $0.scope).suffix(6)) }
        return model
    }

    /// Entries first seen 100 days ago, so each of `keys` is unused.
    private func age(_ model: AppModel, _ keys: [RoleKey]) {
        model.usageNow = { Self.now.addingTimeInterval(-100 * Self.day) }
        model.state.roleUsage.observe(tenant: Sample.tenantKey, discovered: Set(keys), now: model.usageNow())
        model.usageNow = { Self.now }
    }

    private func activateDirectly(_ model: AppModel, _ key: RoleKey, times: Int) async {
        for _ in 0..<times {
            // Each is an activation of its own: one that is still active would be left alone.
            model.active[key] = nil
            _ = await model.activate([ActivationRequest(roleKey: key, duration: .seconds(3600), justification: "j")])
        }
    }

    private func stubEntraActivation() async -> StubHTTPClient {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleInstances", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201,
            body: Data(#"{"id":"created-request","targetScheduleId":"created-schedule","roleDefinitionId":"role-def","directoryScopeId":"/","status":"Provisioned"}"#.utf8))
        return http
    }

    // MARK: Recording

    @Test func discoveryStampsFirstSeen() async {
        let model = await seeded([])
        defer { cleanup(model) }
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [Sample.role(Sample.entraKey, name: "A")])
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.firstSeen == Self.now)
    }

    @Test func emptyDiscoveryDropsNothingEvenWithManualRoles() async {
        let manual = entra("manual")
        let model = await seeded([manual])
        defer { cleanup(model) }
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [Sample.role(Sample.entraKey, name: "A")])
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [])
        #expect(model.state.roleUsage.entry(Sample.entraKey) != nil)
    }

    @Test func partialOrFailedRefreshDropsNothing() async {
        let http = StubHTTPClient()
        await http.on("GET", "", status: 500)
        let model = await seeded([Sample.entraKey], http: http)
        defer { cleanup(model) }
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [Sample.role(Sample.entraKey, name: "A"), Sample.role(Sample.groupKey, name: "G")])
        // A refresh that read only some kinds, or hit errors, never reaches observeDiscoveredRoles
        // (the guard in refresh); it must leave the log as it was.
        await model.refresh(Sample.tenantKey, kinds: [.group], interactive: false)
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(Sample.entraKey) != nil)
        #expect(model.state.roleUsage.entry(Sample.groupKey) != nil)
    }

    /// Every read succeeds; the Entra role is active.
    private func activeEntraHTTP() async throws -> StubHTTPClient {
        let http = StubHTTPClient()
        await http.on("GET", "", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        let start = Self.now.addingTimeInterval(-600), end = Self.now.addingTimeInterval(3600)
        let instances: [String: Any] = ["value": [
            ["id": "instance", "roleAssignmentScheduleId": "schedule", "roleDefinitionId": "role-def", "directoryScopeId": "/",
             "assignmentType": "Activated", "startDateTime": GraphJSON.encoderDateString(start), "endDateTime": GraphJSON.encoderDateString(end)],
        ]]
        await http.on("GET", "roleAssignmentScheduleInstances", body: try JSONSerialization.data(withJSONObject: instances))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        return http
    }

    @Test func seenActiveOnRefreshSetsLastUsed() async throws {
        let model = await seeded([Sample.entraKey], http: try await activeEntraHTTP())
        defer { cleanup(model) }
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.lastUsed == Self.now)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.recentDirect.isEmpty == true)
    }

    @Test func seenActiveIsStampedAtMostDaily() async throws {
        let model = await seeded([Sample.entraKey], http: try await activeEntraHTTP())
        defer { cleanup(model) }
        await model.refresh(Sample.tenantKey, interactive: false)
        model.usageNow = { Self.now.addingTimeInterval(300) }
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.lastUsed == Self.now)
        let nextDay = Self.now.addingTimeInterval(Self.day + 60)
        model.usageNow = { nextDay }
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.lastUsed == nextDay)
    }

    @Test func consentBlockedOrFailedRefreshStillStampsFirstSeen() async {
        let http = StubHTTPClient()
        await http.on("GET", "", status: 500)
        let model = await seeded([Sample.entraKey], http: http)
        defer { cleanup(model) }
        let recorded = entra("recorded")
        model.state.roleUsage.markUsed(recorded, direct: false, now: Self.now.addingTimeInterval(-Self.day))
        // Every read fails: the roles already listed stay, and are stamped.
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.firstSeen == Self.now)
        #expect(model.state.roleUsage.entry(recorded) != nil)
        // Consent blocked: the same holds for a role that appears while it is.
        let later = entra("later")
        model.state.tenants[0].discoveryMode = .manualRoles
        model.roles[Sample.tenantKey]?.append(Sample.role(later, name: "Later"))
        model.usageNow = { Self.now.addingTimeInterval(60) }
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.state.roleUsage.entry(later)?.firstSeen == Self.now.addingTimeInterval(60))
        #expect(model.state.roleUsage.entry(recorded) != nil)
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.firstSeen == Self.now)
    }

    @Test func directActivationCountsTowardsSuggestion() async {
        let model = await seeded([Sample.entraKey], http: await stubEntraActivation())
        defer { cleanup(model) }
        await activateDirectly(model, Sample.entraKey, times: 3)
        #expect(model.suggestedFavorites.map(\.key) == [Sample.entraKey])
    }

    @Test func profileRunDoesNot() async {
        let model = await seeded([Sample.entraKey], http: await stubEntraActivation())
        defer { cleanup(model) }
        for _ in 0..<3 {
            _ = await model.activate([ActivationRequest(roleKey: Sample.entraKey, duration: .seconds(3600), justification: "j")], profileRunId: UUID())
        }
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.lastUsed == Self.now)
        #expect(model.suggestedFavorites.isEmpty)
    }

    @Test func usageFollowsRekeyedManualRole() async {
        let http = StubHTTPClient()
        let definition = "/subscriptions/sub-1/providers/Microsoft.Authorization/roleDefinitions/def-1"
        await http.on("GET", "roleDefinitions", body: Data(#"{"value":[{"id":"\#(definition)","name":"def-1","properties":{"roleName":"Contributor"}}]}"#.utf8))
        await http.on("GET", "roleEligibilityScheduleInstances", body: Data(#"""
            {"value":[{"name":"e","id":"e","properties":{"scope":"/subscriptions/sub-1","roleDefinitionId":"\#(definition)","principalId":"p","status":"Provisioned","roleEligibilityScheduleId":"/x/sched"}}]}
            """#.utf8))
        await http.on("PUT", "roleAssignmentScheduleRequests", status: 201, body: Data(#"""
            {"name":"n","id":"n","properties":{"scope":"/subscriptions/sub-1","roleDefinitionId":"\#(definition)","principalId":"p","status":"Provisioned","targetRoleAssignmentScheduleId":"s","scheduleInfo":{"expiration":{"type":"AfterDuration","duration":"PT1H"}}}}
            """#.utf8))
        let manual = Sample.key(.azureResource(scope: "/subscriptions/sub-1", roleDefinitionId: "Contributor"))
        let answered = Sample.key(.azureResource(scope: "/subscriptions/sub-1", roleDefinitionId: definition))
        let model = await seeded([manual], http: http)
        defer { cleanup(model) }
        _ = await model.activate([ActivationRequest(roleKey: manual, duration: .seconds(3600), justification: "j")])
        #expect(model.state.roleUsage.entry(answered)?.lastUsed == Self.now)
    }

    // MARK: Rarely used

    @Test func rarelyUsedExcludesActiveFavouriteAndProfileMembers() async {
        let keys = (1...4).map { entra("r\($0)") }
        let model = await seeded(keys)
        defer { cleanup(model) }
        age(model, keys)
        model.active[keys[0]] = Sample.assignment(keys[0])
        #expect(model.setFavorite(keys[1], name: "Two", true))
        _ = model.saveProfile(name: "Ops", keys: [keys[2]])
        #expect(keys.prefix(3).allSatisfy { !model.isRarelyUsed($0) })
        #expect(model.isRarelyUsed(keys[3]))
    }

    @Test func foldNeedsThreeAndIsOffWhileSearching() async {
        let keys = (1...3).map { entra("r\($0)") }
        let model = await seeded(keys + [entra("fresh")])
        defer { cleanup(model) }
        age(model, Array(keys.prefix(2)))
        #expect(model.foldedRoles(for: Sample.tenantKey, tab: .all).rare.isEmpty)
        age(model, keys)
        let folded = model.foldedRoles(for: Sample.tenantKey, tab: .all)
        #expect(folded.rare.map(\.key) == keys)
        #expect(folded.main.map(\.key) == [entra("fresh")])
        model.searchQuery = "R-"
        let searching = model.foldedRoles(for: Sample.tenantKey, tab: .all)
        #expect(searching.rare.isEmpty)
        #expect(searching.main.count == 4)
    }

    @Test func collapsedGroupIsNotInVisibleRoleKeys() async {
        let keys = (1...3).map { entra("r\($0)") }
        let fresh = entra("fresh")
        let model = await seeded(keys + [fresh])
        defer { cleanup(model) }
        age(model, keys)
        #expect(model.listRows(for: Sample.tenantKey) == [fresh])
        model.toggleRarelyUsed(.roles, in: Sample.tenantKey)
        #expect(Set(model.listRows(for: Sample.tenantKey)) == Set(keys + [fresh]))
        model.toggleRarelyUsed(.roles, in: Sample.tenantKey)
        #expect(model.listRows(for: Sample.tenantKey) == [fresh])
    }

    @Test func collapsedAzureGroupIsNotInVisibleRoleKeys() async {
        let keys = (1...3).map { azure("r\($0)") }
        let fresh = azure("fresh")
        let model = await seeded(keys + [fresh])
        defer { cleanup(model) }
        age(model, keys)
        #expect(model.listRows(for: Sample.tenantKey) == [fresh])
        model.toggleRarelyUsed(.azure, in: Sample.tenantKey)
        #expect(Set(model.listRows(for: Sample.tenantKey)) == Set(keys + [fresh]))
    }

    // MARK: Suggestions

    @Test func noSuggestionsWhenSidebarIsFull() async {
        let model = await seeded([Sample.entraKey], http: await stubEntraActivation())
        defer { cleanup(model) }
        await activateDirectly(model, Sample.entraKey, times: 3)
        for i in 0..<ProfilePins.limit {
            let p = model.saveProfile(name: "P\(i)", keys: [entra("x\(i)")])!
            #expect(model.setPinned(id: p.id, true))
        }
        #expect(model.suggestedFavorites.isEmpty)
    }

    @Test func unstarringDismisses() async {
        let model = await seeded([Sample.entraKey], http: await stubEntraActivation())
        defer { cleanup(model) }
        await activateDirectly(model, Sample.entraKey, times: 3)
        #expect(model.setFavorite(Sample.entraKey, name: "A", true))
        #expect(model.suggestedFavorites.isEmpty)
        #expect(model.setFavorite(Sample.entraKey, name: "A", false))
        #expect(model.suggestedFavorites.isEmpty)
    }

    @Test func showingASuggestionOpensItsCardInTheRoleList() async {
        let model = await seeded([Sample.entraKey, Sample.groupKey])
        defer { cleanup(model) }
        model.active[Sample.groupKey] = Sample.assignment(Sample.groupKey)
        model.panelTab = .groups
        model.showSuggestion(Sample.entraKey)
        #expect(model.panelContent == .roleList)
        #expect(model.navigableRoles.contains(Sample.entraKey))
        #expect(model.expandedActivation == ActivationCardHost(key: Sample.entraKey, place: .roleList))
    }

    @Test func unpinningOrDeletingAFavouriteDismisses() async {
        let model = await seeded([Sample.entraKey, Sample.groupKey])
        defer { cleanup(model) }
        #expect(model.setFavorite(Sample.entraKey, name: "A", true))
        #expect(model.setFavorite(Sample.groupKey, name: "G", true))
        let profileId = { (key: RoleKey) in model.state.profiles.first { $0.entries.map(\.roleKey) == [key] }!.id }
        #expect(model.setPinned(id: profileId(Sample.entraKey), false))
        #expect(model.state.roleUsage.entry(Sample.entraKey)?.dismissed == true)
        model.deleteProfile(id: profileId(Sample.groupKey))
        #expect(model.state.roleUsage.entry(Sample.groupKey)?.dismissed == true)
        // Not favourites: a pinned profile of two roles, an unpinned profile of one.
        let pair = model.saveProfile(name: "Ops", keys: [entra("x"), entra("y")])!
        #expect(model.setPinned(id: pair.id, true))
        #expect(model.setPinned(id: pair.id, false))
        let solo = model.saveProfile(name: "Solo", keys: [entra("z")])!
        model.deleteProfile(id: solo.id)
        #expect([entra("x"), entra("y"), entra("z")].allSatisfy { model.state.roleUsage.entry($0) == nil })
    }

    @Test func dismissedSuggestionStaysAwayAfterRediscovery() async {
        let model = await seeded([Sample.entraKey], http: await stubEntraActivation())
        defer { cleanup(model) }
        let role = Sample.role(Sample.entraKey, name: "A")
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [role])
        model.dismissSuggestion(Sample.entraKey)
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [Sample.role(Sample.groupKey, name: "G")])
        await model.observeDiscoveredRoles(Sample.tenantKey, discovered: [role])
        await activateDirectly(model, Sample.entraKey, times: 3)
        #expect(model.suggestedFavorites.isEmpty)
    }
}

import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct ProfileDeactivationTests {
    private func setup(_ http: StubHTTPClient) async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let network = NetworkMonitor(forcedOnline: false)
        let model = await makeModel(state: state, http: http, network: network, ownAppViaLoopback: false)
        network.simulatePathChange(online: true)
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Reader")]
        return model
    }

    @Test func runRecordsActualOutcomesAndIgnoresSkippedRolesAfterEdits() async {
        let model = await setup(StubHTTPClient())
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey, Sample.groupKey])!
        let run = ProfileRun(profileId: profile.id, profileName: profile.name)
        model.state.profileRuns.append(run)
        let assignment = ActiveAssignment(roleKey: Sample.entraKey, assignmentId: "request", startDateTime: .now,
                                          endDateTime: .now.addingTimeInterval(3600), status: .active, scheduleId: "owned")
        model.recordProfileOutcome(.init(roleKey: Sample.entraKey, result: .activated(assignment)), runId: run.id)
        model.recordProfileOutcome(.init(roleKey: Sample.entraKey, result: .activated(assignment)), runId: run.id)
        model.updateProfile(id: profile.id, keys: [Sample.azureKey])
        #expect(model.state.profileRuns[0].entries.count == 1)
        #expect(model.state.profileRuns[0].entries[0].assignment == assignment)
        #expect(model.state.profileRuns[0].entries[0].displayName == "Reader")
    }

    @Test func deactivationIsAPageOverTheProfileThatEscapeLeavesOnlyWhenIdle() async {
        let model = await setup(StubHTTPClient())
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!
        let run = ProfileRun(profileId: profile.id, profileName: profile.name)
        model.state.profileRuns.append(run)
        model.openProfileDeactivation(profile.id)
        #expect(model.panelContent == .deactivateProfile(profile.id))
        // While a role is being ended, Escape stays on the page.
        model.profileDeactivationProgress[run.id] = [Sample.entraKey: .working]
        #expect(model.handleEscape())
        #expect(model.panelContent == .deactivateProfile(profile.id))
        model.profileDeactivationProgress[run.id] = [Sample.entraKey: .succeeded]
        #expect(model.handleEscape())
        #expect(model.panelContent == .profile(profile.id))
        // Another place in the sidebar closes the page too.
        model.openProfileDeactivation(profile.id)
        model.select(.allTenants)
        model.showProfile(profile.id)
        #expect(model.panelContent == .profile(profile.id))
    }

    @Test func aPassTargetsOnlyCheckedEntriesThatMayEndAndLeavesSharedOnesUnchecked() async {
        let model = await setup(StubHTTPClient())
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Incident response", keys: [Sample.entraKey, Sample.groupKey, Sample.azureKey])!
        _ = model.saveProfile(name: "SOC baseline", keys: [Sample.groupKey])
        let start = Date.now.addingTimeInterval(-600), end = Date.now.addingTimeInterval(3000)
        func owned(_ key: RoleKey, _ id: String, start: Date = start) -> ActiveAssignment {
            ActiveAssignment(roleKey: key, assignmentId: id, startDateTime: start, endDateTime: end, status: .active, scheduleId: id)
        }
        // Azure was already active when the run started, so the run never recorded it.
        let run = ProfileRun(profileId: profile.id, profileName: profile.name, entries: [
            .init(assignment: owned(Sample.entraKey, "contributor"), displayName: "Contributor"),
            .init(assignment: owned(Sample.groupKey, "secadmin"), displayName: "Security Administrator"),
        ])
        model.state.profileRuns = [run]
        model.active = ActiveStore([owned(Sample.entraKey, "contributor"), owned(Sample.groupKey, "secadmin"), owned(Sample.azureKey, "owner")])

        let shared = model.profileRunSharedEntries(run)
        #expect(shared == [Sample.groupKey])
        #expect(model.profileRunTargets(run, excluding: shared) == [Sample.entraKey])
        // Editing today's profile does not change what the run owns.
        model.updateProfile(id: profile.id, keys: [Sample.azureKey])
        #expect(model.profileRunTargets(run, excluding: shared) == [Sample.entraKey])

        // A later activation of the same role is not this run's assignment.
        model.active.replace(Sample.entraKey, with: [owned(Sample.entraKey, "later", start: .now.addingTimeInterval(-400))])
        #expect(model.profileRunReadiness(run.entries[0]) == .skipped("Assignment replaced"))
        #expect(model.profileRunTargets(run, excluding: shared).isEmpty)
        // It is offered for clearing instead, so the run does not linger on it.
        #expect(model.profileRunEnded(run, excluding: shared) == [Sample.entraKey])

        // Inside the minimum period it is blocked, with the reason, and not counted.
        var fresh = run
        fresh.entries[0].assignment = owned(Sample.entraKey, "fresh", start: .now.addingTimeInterval(-10))
        model.active.replace(Sample.entraKey, with: [fresh.entries[0].assignment])
        if case .blocked(let reason)? = model.profileRunReadiness(fresh.entries[0]) { #expect(reason.contains("minimum activation period")) }
        else { Issue.record("expected a blocked entry") }
        #expect(model.profileRunTargets(fresh, excluding: []) == [Sample.groupKey])
    }

    @Test func completedRunsStayInHistoryButDoNotOfferAnotherAction() async {
        let model = await setup(StubHTTPClient())
        defer { cleanup(model) }
        let profileId = UUID()
        let completed = ProfileRun.Entry(assignment: Sample.assignment(Sample.entraKey), displayName: "Reader", completed: true)
        model.state.profileRuns = [ProfileRun(profileId: profileId, profileName: "Ops", entries: [completed])]

        #expect(model.profileRuns(for: profileId).isEmpty)
        #expect(model.profileRunHistory(for: profileId).count == 1)
    }

    @Test func stalePlanCannotReactivatePreexistingRole() async {
        let http = StubHTTPClient()
        let model = await setup(http)
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!
        let plan = model.plan(for: profile.id)
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey)
        let outcomes = await model.runProfile(id: profile.id, items: plan, justification: "test", ticket: nil)
        #expect(outcomes.isEmpty)
        #expect(model.state.profileRuns.allSatisfy { $0.entries.isEmpty })
        #expect(await http.requests.filter { $0.method == "POST" }.isEmpty)
        #expect(model.active[Sample.entraKey] != nil)
    }

    @Test func anEndedActivationStillInTheActiveListDoesNotBlockTheRun() async {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleInstances", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201,
            body: Data(#"{"id":"created-request","targetScheduleId":"created-schedule","roleDefinitionId":"role-def","directoryScopeId":"/","status":"Provisioned"}"#.utf8))
        let model = await setup(http)
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!
        // Ended 30 s ago: inside the grace period the lapse sweep leaves it in `active`.
        model.active[Sample.entraKey] = ActiveAssignment(roleKey: Sample.entraKey, assignmentId: "old", startDateTime: .now.addingTimeInterval(-3600),
                                                         endDateTime: .now.addingTimeInterval(-30), status: .active)
        let plan = model.plan(for: profile.id)
        #expect(plan.map(\.disposition) == [.activate])
        let outcomes = await model.runProfile(id: profile.id, items: plan, justification: "test", ticket: nil)
        #expect(outcomes.count == 1)
        #expect(await http.requests.filter { $0.method == "POST" }.count == 1)
    }

    @Test func profileExecutionPersistsOnlyAssignmentsItCreated() async {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleInstances", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201,
            body: Data(#"{"id":"created-request","targetScheduleId":"created-schedule","roleDefinitionId":"role-def","directoryScopeId":"/","status":"Provisioned"}"#.utf8))
        let model = await setup(http)
        defer { cleanup(model) }
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey, Sample.groupKey])!
        model.roles[Sample.tenantKey, default: []].append(Sample.role(Sample.groupKey, name: "Group"))
        model.active[Sample.groupKey] = Sample.assignment(Sample.groupKey)
        let outcomes = await model.runProfile(id: profile.id, items: model.plan(for: profile.id), justification: "test", ticket: nil)
        #expect(outcomes.count == 1)
        #expect(model.state.profileRuns.count == 1)
        #expect(model.state.profileRuns.first?.entries.map { $0.assignment.roleKey } == [Sample.entraKey])
        #expect(model.state.profileRuns.first?.entries.first?.assignment.scheduleId == "created-schedule")
        #expect(await http.requests.filter { $0.method == "POST" }.count == 1)
    }

    @Test func aDeactivatedRoleStaysGoneWhileTheServiceStillListsIt() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        let start = Date.now.addingTimeInterval(-600), end = Date.now.addingTimeInterval(3600)
        let instances: [String: Any] = ["value": [
            ["id": "instance", "roleAssignmentScheduleId": "schedule", "roleDefinitionId": "role-def", "directoryScopeId": "/",
             "assignmentType": "Activated", "startDateTime": GraphJSON.encoderDateString(start), "endDateTime": GraphJSON.encoderDateString(end)],
        ]]
        await http.on("GET", "roleAssignmentScheduleInstances", body: try JSONSerialization.data(withJSONObject: instances))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: Data(#"{"id":"deactivation","status":"Provisioned","roleDefinitionId":"role-def"}"#.utf8))
        let model = await setup(http)
        defer { cleanup(model) }
        let assignment = ActiveAssignment(roleKey: Sample.entraKey, assignmentId: "instance", startDateTime: start,
                                          endDateTime: end, status: .active, scheduleId: "schedule")
        // Coming online started a refresh of its own; while it runs, the ones below would be no-ops.
        while model.lastRefresh == .distantPast || !model.busy.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        model.active[Sample.entraKey] = assignment
        #expect(await model.deactivate(Sample.entraKey) == .succeeded)
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.active[Sample.entraKey] == nil)
        // Past the window the service is believed again.
        model.deactivated[Sample.entraKey] = (assignment, .now.addingTimeInterval(-301))
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.active[Sample.entraKey] != nil)
        // Activating from here forgets the deactivation at once.
        model.active[Sample.entraKey] = nil
        model.deactivated[Sample.entraKey] = (assignment, .now)
        _ = await model.activate([ActivationRequest(roleKey: Sample.entraKey, duration: .seconds(3600), justification: "test")])
        #expect(model.deactivated[Sample.entraKey] == nil)
    }

    @Test func failedRoleRetriesButCompletedRoleNeverWritesAgain() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        let start = Date.now.addingTimeInterval(-600), end = Date.now.addingTimeInterval(3600)
        let other = Sample.key(.entraDirectory(roleDefinitionId: "other", directoryScopeId: "/"))
        let instances: [String: Any] = ["value": ["role-def", "other"].map { id in
            ["id": "instance-" + id, "roleAssignmentScheduleId": "schedule-" + id,
             "roleDefinitionId": id, "directoryScopeId": "/", "assignmentType": "Activated",
             "startDateTime": GraphJSON.encoderDateString(start), "endDateTime": GraphJSON.encoderDateString(end)]
        }]
        await http.on("GET", "roleAssignmentScheduleInstances", body: try JSONSerialization.data(withJSONObject: instances))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests") { request in
            let body = (try? JSONSerialization.jsonObject(with: request.body ?? Data())) as? [String: Any]
            if body?["roleDefinitionId"] as? String == "other" {
                return HTTPResponse(status: 400, body: Data(#"{"error":{"code":"BadRequest","message":"temporary failure"}}"#.utf8))
            }
            return HTTPResponse(status: 201, body: Data(#"{"id":"deactivation","status":"Provisioned","roleDefinitionId":"role-def"}"#.utf8))
        }
        let model = await setup(http)
        defer { cleanup(model) }
        let entries = [Sample.entraKey, other].map { key in
            let id = key == Sample.entraKey ? "role-def" : "other"
            return ProfileRun.Entry(assignment: ActiveAssignment(roleKey: key, assignmentId: "request-" + id,
                startDateTime: start, endDateTime: end, status: .active, scheduleId: "schedule-" + id), displayName: id)
        }
        let run = ProfileRun(profileId: UUID(), profileName: "Ops", entries: entries)
        model.state.profileRuns = [run]
        await model.deactivateProfileRun(run.id)
        #expect(model.state.profileRuns[0].entries.map(\.completed) == [true, false])
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: Data(#"{"id":"deactivation","status":"Provisioned","roleDefinitionId":"role-def"}"#.utf8))
        await model.deactivateProfileRun(run.id)
        #expect(model.state.profileRuns[0].entries.allSatisfy { $0.completed })
        #expect(await http.requests.filter { $0.method == "POST" }.count == 3)
    }

    @Test func restrictedRunDeactivatesOnlyChosenRolesAndLeavesOthersRetryable() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        let start = Date.now.addingTimeInterval(-600), end = Date.now.addingTimeInterval(3600)
        let other = Sample.key(.entraDirectory(roleDefinitionId: "other", directoryScopeId: "/"))
        let instances: [String: Any] = ["value": ["role-def", "other"].map { id in
            ["id": "instance-" + id, "roleAssignmentScheduleId": "schedule-" + id,
             "roleDefinitionId": id, "directoryScopeId": "/", "assignmentType": "Activated",
             "startDateTime": GraphJSON.encoderDateString(start), "endDateTime": GraphJSON.encoderDateString(end)]
        }]
        await http.on("GET", "roleAssignmentScheduleInstances", body: try JSONSerialization.data(withJSONObject: instances))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: Data(#"{"id":"deactivation","status":"Provisioned","roleDefinitionId":"role-def"}"#.utf8))
        let model = await setup(http)
        defer { cleanup(model) }
        let entries = [Sample.entraKey, other].map { key in
            let id = key == Sample.entraKey ? "role-def" : "other"
            return ProfileRun.Entry(assignment: ActiveAssignment(roleKey: key, assignmentId: "request-" + id,
                startDateTime: start, endDateTime: end, status: .active, scheduleId: "schedule-" + id), displayName: id)
        }
        let run = ProfileRun(profileId: UUID(), profileName: "Ops", entries: entries)
        model.state.profileRuns = [run]
        await model.deactivateProfileRun(run.id, only: [Sample.entraKey])
        #expect(model.state.profileRuns[0].entries.map(\.completed) == [true, false])
        #expect(model.profileDeactivationProgress[run.id]?[other] == nil)
        #expect(await http.requests.filter { $0.method == "POST" }.count == 1)
        // The omitted role stays available to a later, unrestricted pass.
        #expect(model.profileRuns(for: run.profileId).count == 1)
    }
}

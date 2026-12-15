import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Two activations of one entitlement (direct and through a group) are two assignments from the
/// provider's answer to the row, and a write names exactly one of them.
@MainActor
struct AppModelInstanceTests {
    private let start = Date.now.addingTimeInterval(-600)

    private func instance(_ id: String, schedule: String, memberType: String, minutes: Double) -> [String: Any] {
        ["id": id, "roleAssignmentScheduleId": schedule, "roleDefinitionId": "role-def", "directoryScopeId": "/",
         "assignmentType": "Activated", "memberType": memberType, "startDateTime": GraphJSON.encoderDateString(start),
         "endDateTime": GraphJSON.encoderDateString(Date.now.addingTimeInterval(minutes * 60))]
    }

    /// Online, refreshed once from a service that lists the direct instance (twice: a second
    /// representation of it) and the one through a group.
    private func setup(_ http: StubHTTPClient) async throws -> AppModel {
        await http.on("GET", "", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        let instances = ["value": [instance("i-direct", schedule: "s-direct", memberType: "Direct", minutes: 42),
                                   instance("i-ops", schedule: "s-ops", memberType: "Group", minutes: 18),
                                   instance("i-direct-again", schedule: "s-direct", memberType: "Direct", minutes: 42)]]
        await http.on("GET", "roleAssignmentScheduleInstances", body: try JSONSerialization.data(withJSONObject: instances))
        await http.on("GET", "roleAssignmentScheduleRequests", body: Data(#"{"value":[]}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: Data(#"{"id":"deactivation","status":"Provisioned","roleDefinitionId":"role-def"}"#.utf8))
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let network = NetworkMonitor(forcedOnline: false)
        let model = await makeModel(state: state, http: http, network: network, ownAppViaLoopback: false)
        network.simulatePathChange(online: true)
        while model.lastRefresh == .distantPast || !model.busy.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        await model.refresh(Sample.tenantKey, interactive: false)
        return model
    }

    @Test func aRefreshKeepsBothInstancesAndMergesARepeatedOne() async throws {
        let model = try await setup(StubHTTPClient())
        defer { cleanup(model) }
        let rows = model.active.instances(for: Sample.entraKey)
        #expect(rows.count == 2)
        #expect(Set(rows.map(\.id)).count == 2)
        #expect(Set(rows.map(\.source)) == [.direct, .group(nil)])
        #expect(model.totalActiveCount == 2)
        #expect(model.activeRowsOrdered.count == 2)
    }

    @Test func deactivatingOneInstanceNamesItAndLeavesItsSibling() async throws {
        let http = StubHTTPClient()
        let model = try await setup(http)
        defer { cleanup(model) }
        let direct = try #require(model.active.instances(for: Sample.entraKey).first { $0.scheduleId == "s-direct" })
        #expect(await model.deactivate(direct.id) == .succeeded)
        let posts = await http.requests.filter { $0.method == "POST" }
        #expect(posts.count == 1)
        #expect(String(decoding: posts[0].body ?? Data(), as: UTF8.self).contains("s-direct"))
        #expect(model.active.instances(for: Sample.entraKey).map(\.scheduleId) == ["s-ops"])
        // The sibling's row shows none of the other one's progress.
        #expect(model.deactivationPhase(for: model.active[Sample.entraKey]!) == nil)
        #expect(model.deactivationPhase(for: direct) == .succeeded)
        // A read that still lists the ended instance brings back neither it nor a copy of the sibling.
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.active.instances(for: Sample.entraKey).map(\.scheduleId) == ["s-ops"])
    }

    @Test func extendingARoleWithTwoAssignmentsEndsNeither() async throws {
        let http = StubHTTPClient()
        let model = try await setup(http)
        defer { cleanup(model) }
        let request = ActivationRequest(roleKey: Sample.entraKey, duration: .seconds(3600), justification: "again")
        let ops = try #require(model.active.instances(for: Sample.entraKey).first { $0.scheduleId == "s-ops" })
        await model.extend(request, replacing: ops.id)
        #expect(await http.requests.filter { $0.method == "POST" }.isEmpty)
        #expect(model.active.instances(for: Sample.entraKey).count == 2)
        guard case .failed = model.progress[Sample.entraKey] else { Issue.record("expected a refusal"); return }
    }

    @Test func aRoleLevelDeactivationRefusesToChooseBetweenInstances() async throws {
        let http = StubHTTPClient()
        let model = try await setup(http)
        defer { cleanup(model) }
        #expect(await model.deactivate(Sample.entraKey) == .blocked(AppModel.ambiguousDeactivation))
        #expect(await http.requests.filter { $0.method == "POST" }.isEmpty)
        #expect(model.active.instances(for: Sample.entraKey).count == 2)
    }

    @Test func instancesWithNoScheduleCannotBeDeactivatedFromHere() async throws {
        let http = StubHTTPClient()
        let model = try await setup(http)
        defer { cleanup(model) }
        func unnamed(_ id: String) -> ActiveAssignment {
            ActiveAssignment(roleKey: Sample.entraKey, assignmentId: id, startDateTime: start, endDateTime: .now.addingTimeInterval(3600), status: .active)
        }
        model.active = ActiveStore([unnamed("x"), unnamed("y")])
        #expect(model.deactivationUnavailableReason(unnamed("x")) != nil)
        #expect(await model.deactivate(unnamed("x").id) == .blocked(AppModel.ambiguousDeactivation))
        #expect(await http.requests.filter { $0.method == "POST" }.isEmpty)
    }

    @Test func oneInstanceLapsingLeavesTheOther() async throws {
        let model = try await setup(StubHTTPClient())
        defer { cleanup(model) }
        var ops = try #require(model.active.instances(for: Sample.entraKey).first { $0.scheduleId == "s-ops" })
        ops.endDateTime = .now.addingTimeInterval(-120)
        model.active.upsert(ops)
        await model.dropLapsedAssignments()
        #expect(model.active.instances(for: Sample.entraKey).map(\.scheduleId) == ["s-direct"])
    }
}

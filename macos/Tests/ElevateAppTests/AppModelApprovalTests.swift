import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// The two request queues of Active access: whose request is which, what may be sent, and what a
/// list says when it could not be read.
@MainActor
struct AppModelApprovalTests {
    private static let other = TenantKey(identityId: Sample.identityId, tenantId: "tenant-2")
    private static let source = AccessSource(tenant: Sample.tenantKey, kind: .entraDirectory, list: .review)

    /// Lets a test change what the service answers between calls.
    private final class Box: @unchecked Sendable {
        private let lock = NSLock()
        private var values: [Data]
        init(_ values: [Data]) { self.values = values }
        /// The next answer; the last one repeats.
        func next() -> Data { lock.withLock { values.count > 1 ? values.removeFirst() : values[0] } }
    }

    private func row(_ id: String = "req-1", action: String = "selfActivate", scope: String = "/", reason: String = "INC-1842", created: String = "2026-12-15T09:12:00Z") -> [String: Any] {
        ["id": id, "status": "PendingApproval", "action": action, "principalId": "maya", "roleDefinitionId": "owner", "directoryScopeId": scope,
         "justification": reason, "createdDateTime": created, "roleDefinition": ["displayName": "Owner"], "principal": ["displayName": "Maya Chen"],
         "scheduleInfo": ["expiration": ["type": "afterDuration", "duration": "PT2H"]]]
    }

    private func page(_ rows: [[String: Any]]) -> Data { try! JSONSerialization.data(withJSONObject: ["value": rows]) }

    /// Online, with Entra's approver list answering `lists` in turn and everything else empty.
    private func setup(_ lists: [Data], patch: Int = 204, notifier: any ExpiryNotifying = NoopNotifier()) async throws -> (AppModel, StubHTTPClient) {
        let http = StubHTTPClient(), box = Box(lists)
        await http.on("GET", "https://", body: Data(#"{"value":[]}"#.utf8))
        await http.on("GET", "/me?", body: Data(#"{"id":"principal"}"#.utf8))
        await http.on("GET", "roleAssignmentScheduleRequests/filterByCurrentUser(on='approver')") { _ in HTTPResponse(status: 200, body: box.next()) }
        await http.on("GET", "/steps", body: Data(#"{"value":[{"id":"step-1","status":"InProgress","assignedToMe":true}]}"#.utf8))
        await http.on("PATCH", "/steps/step-1", status: patch, body: patch == 204 ? Data() : Data(#"{"error":{"code":"ServerError","message":"broken"}}"#.utf8))
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, http: http, online: false, network: NetworkMonitor(forcedOnline: true), notifier: notifier)
        while model.lastRefresh == .distantPast || !model.busy.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        return (model, http)
    }

    private func settle(_ model: AppModel) async throws {
        try await Task.sleep(for: .milliseconds(50))
        while !model.busy.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
    }

    private func patches(_ http: StubHTTPClient) async -> Int { await http.requests.filter { $0.method == "PATCH" }.count }

    private func request(_ id: String = "req", tenant: TenantKey = Sample.tenantKey, kind: RoleScopeKind = .entraDirectory, created: Date? = nil,
                         name: String = "Owner", requester: String = "Maya Chen") -> ApprovalRequest {
        ApprovalRequest(id: id, tenantKey: tenant, kind: kind, action: .activate, targetName: name, targetId: "owner", scopePath: "/",
                        requesterName: requester, createdAt: created, decisionRef: id)
    }

    // MARK: Identity

    @Test func oneIdUnderTwoTenantsAndTwoProvidersIsFourRequests() async {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant(), Sample.tenant(tenantId: "tenant-2", name: "Fabrikam")]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        for tenant in [Sample.tenantKey, Self.other] {
            for kind in [RoleScopeKind.entraDirectory, .group] { model.approvals[tenant, default: [:]][kind] = [request("same", tenant: tenant, kind: kind)] }
        }
        #expect(Set(model.approvals(in: nil).map(\.key)).count == 4)
        let wanted = ApprovalKey(tenantKey: Self.other, kind: .group, requestId: "same")
        #expect(model.approval(wanted)?.key == wanted)
        // An error, or a decision on its way, belongs to one of them.
        model.approvalErrors[wanted] = "x"
        model.decisionInFlight = [wanted]
        model.dropApprovals { $0 == Sample.tenantKey }
        #expect(model.approvalErrors[wanted] == "x" && model.decisionInFlight == [wanted])
        #expect(model.approvals(in: nil).count == 2)
        model.dropApprovals { $0 == Self.other }
        #expect(model.approvalErrors.isEmpty && model.decisionInFlight.isEmpty)
    }

    @Test func requestsAreAnnouncedOnceByTheirFullKeyAndOldIdsAreNotReplayed() async {
        let notifier = RecordingNotifier()
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant(), Sample.tenant(tenantId: "tenant-2", name: "Fabrikam")]
        let model = await makeModel(state: state, notifier: notifier)
        defer { cleanup(model) }
        model.settings.seenApprovalIds = ["old"]
        model.approvals = [Sample.tenantKey: [.entraDirectory: [request("old"), request("new")]], Self.other: [.entraDirectory: [request("new", tenant: Self.other)]]]
        await model.announceNewApprovals()
        #expect(await notifier.notifications.count == 2)
        await model.announceNewApprovals()
        #expect(await notifier.notifications.count == 2)
        // A list that could not be read says nothing about its requests: they stay known.
        model.approvals = [:]
        model.markFailed(Self.source, PIMError.network("down"))
        model.markRead(AccessSource(tenant: Self.other, kind: .entraDirectory, list: .review))
        model.pruneSeenApprovals()
        #expect(Set(model.settings.seenApprovals.map(\.tenantKey)) == [Sample.tenantKey])
        #expect(model.settings.seenApprovalIds == ["old"])
        model.markRead(Self.source)
        model.pruneSeenApprovals()
        #expect(model.settings.seenApprovals.isEmpty && model.settings.seenApprovalIds.isEmpty)
    }

    // MARK: Lists

    @Test func countsFollowTheScopeAndNotTheSearch() async {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant(), Sample.tenant(tenantId: "tenant-2", name: "Fabrikam")]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        var pending = Sample.assignment(Sample.azureKey, ends: nil)
        pending.status = .pendingApproval
        model.active = ActiveStore([Sample.assignment(Sample.entraKey), pending])
        let now = Date.now
        model.approvals = [Sample.tenantKey: [.entraDirectory: [request("late", created: now), request("early", created: now.addingTimeInterval(-60))]],
                           Self.other: [.entraDirectory: [request("elsewhere", tenant: Self.other, created: now, requester: "Lea Dahl")]]]
        #expect(AccessView.allCases.map(model.accessCount) == [1, 1, 3])
        #expect(model.totalActiveCount == 1)
        #expect(model.approvals(in: Sample.tenantKey).map(\.id) == ["early", "late"])
        model.searchQuery = "lea"
        #expect(model.approvals(in: nil).map(\.id) == ["elsewhere"])
        model.searchQuery = "fabrikam"
        #expect(model.approvals(in: nil).map(\.id) == ["elsewhere"])
        #expect(model.accessCount(.review) == 3)
        model.openReview(in: Self.other)
        #expect(model.panelContent == .home && model.accessView == .review && model.accessScope == Self.other)
        #expect(AccessView.allCases.map(model.accessCount) == [0, 0, 1])
        // The sidebar and the menu bar never follow the scope.
        #expect(model.totalActiveCount == 1 && model.pendingApprovalCount == 3)
        model.openActiveOverview()
        #expect(model.accessView == .active && model.accessScope == nil)
    }

    @Test func thePanelComesBackToAnOpenReviewAndOtherwiseOpensOnActive() async {
        let model = await makeModel()
        defer { cleanup(model) }
        model.openReview()
        model.searchQuery = "maya"
        model.openRequestReview(request().key)
        model.requestDecision = false
        model.requestDraft.denyReason = "not now"
        #expect(model.panelContent == .reviewRequest(request().key))
        // The panel closes on its own when it loses focus: the page and its draft are still there.
        model.panelClosed(); model.panelOpened()
        #expect(model.panelContent == .reviewRequest(request().key) && model.requestDecision == false)
        #expect(model.requestDraft.denyReason == "not now" && model.searchQuery == "maya")
        // Escape steps back from the decision, then to the list, at the request that was open.
        #expect(model.handleEscape())
        #expect(model.requestDecision == nil && model.panelContent == .reviewRequest(request().key))
        #expect(model.handleEscape())
        #expect(model.panelContent == .home && model.accessView == .review && model.lastReviewed == request().key)
        #expect(model.requestDraft.denyReason.isEmpty)
        model.panelClosed(); model.panelOpened()
        #expect(model.accessView == .active && model.searchQuery.isEmpty && model.lastReviewed == nil)
        model.panelClosed()
        model.openReview(request().key)   // a notification
        model.panelOpened()
        #expect(model.accessView == .review && model.lastReviewed == request().key)
    }

    @Test func anEmptyListSaysWhetherItIsEmptyOrUnknown() async throws {
        let network = NetworkMonitor(forcedOnline: true)
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, network: network)
        defer { cleanup(model) }
        while model.lastRefresh == .distantPast || !model.busy.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        model.sources = [:]
        #expect(model.accessEmptyState(.review) == .loading)
        model.markRead(Self.source)
        #expect(model.accessEmptyState(.review) == .empty && model.accessNotices(.review).isEmpty)
        // A list the account may not read is no failure, until it still shows rows.
        model.markFailed(AccessSource(tenant: Sample.tenantKey, kind: .appRole, list: .review), PIMError.forbidden("no"))
        #expect(model.accessEmptyState(.review) == .empty && model.accessNotices(.review).isEmpty && model.unreadableKinds(.review) == 1)
        model.markFailed(AccessSource(tenant: Sample.tenantKey, kind: .group, list: .review), PIMError.interactionRequired)
        #expect(model.accessEmptyState(.review) == .signInRequired)
        model.markFailed(Self.source, PIMError.network("down"))
        #expect(model.accessEmptyState(.review) == .failed)
        #expect(model.accessNotices(.review).count == 1)
        #expect(model.accessEmptyState(.mine) == .loading)
        // The healthy provider's rows can still be acted on; the failed one's only looked at.
        #expect(!model.canAct(on: Self.source) && model.sources[Self.source]?.lastRead != nil)
        #expect(model.canAct(on: AccessSource(tenant: Sample.tenantKey, kind: .azureResource, list: .review)))
        network.simulatePathChange(online: false)
        #expect(model.accessEmptyState(.review) == .offline)
        #expect(!model.canAct(on: AccessSource(tenant: Sample.tenantKey, kind: .azureResource, list: .review)))
    }

    @Test func aRefreshThatFailsForOneProviderKeepsItsRequestsAndMarksThemStale() async throws {
        let (model, http) = try await setup([page([row()])])
        defer { cleanup(model) }
        #expect(model.approvals(in: nil).map(\.id) == ["req-1"] && model.canAct(on: Self.source))
        await http.on("GET", "roleAssignmentScheduleRequests/filterByCurrentUser(on='approver')", status: 500, body: Data())
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.approvals(in: nil).map(\.id) == ["req-1"])
        #expect(!model.canAct(on: Self.source))
        #expect(model.canAct(on: AccessSource(tenant: Sample.tenantKey, kind: .group, list: .review)))
        // Not a failure of the refresh itself.
        #expect(model.tenantErrors[Sample.tenantKey] == nil, "\(model.tenantErrors) \(model.sources)")
    }

    // MARK: Decisions

    @Test func leavingToReviewClosesTheRequestPage() async {
        let model = await makeModel()
        defer { cleanup(model) }
        model.openReview()
        model.openRequestReview(request().key)
        model.accessView = .active
        #expect(model.panelContent != .reviewRequest(request().key))
        model.accessView = .review
        // Still open underneath the other list; another place closes it.
        #expect(model.panelContent == .reviewRequest(request().key))
        model.select(.allTenants)
        #expect(model.reviewingRequest == nil)
    }

    @Test func anAcceptedDecisionRemovesOneRequestAndSendsTheTrimmedReason() async throws {
        let (model, http) = try await setup([page([row(), row("req-2")]), page([row(), row("req-2")]), page([row("req-2")])])
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first { $0.id == "req-1" })
        #expect(await model.decide(shown, approve: false, justification: "  not now \n") == .submitted)
        #expect(model.approvals(in: nil).map(\.id) == ["req-2"])
        #expect(model.accessOutcome == "Denial submitted")
        let sent = try #require(await http.requests.last { $0.method == "PATCH" }?.body)
        #expect(try JSONSerialization.jsonObject(with: sent) as? [String: String] == ["reviewResult": "Deny", "justification": "not now"])
        // Deciding again finds it settled and sends nothing more.
        #expect(await model.decide(shown, approve: true, justification: "") == .noLongerPending)
        #expect(await patches(http) == 1)
    }

    @Test func aLaterStageBringsTheRequestBack() async throws {
        let (model, _) = try await setup([page([row()])])
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first)
        #expect(await model.decide(shown, approve: true, justification: "") == .submitted)
        #expect(model.approvals(in: nil).isEmpty)
        try await settle(model)
        #expect(model.approvals(in: nil).map(\.id) == ["req-1"])
    }

    @Test func nothingIsSentWhenTheRequestIsSettledChangedOrCannotBeChecked() async throws {
        let (model, http) = try await setup([page([row()]), page([row(scope: "/administrativeUnits/au-1")]), page([])])
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first)
        #expect(await model.decide(shown, approve: true, justification: "") == .changed)
        #expect(model.approvalErrors[shown.key] == AppModel.requestChanged)
        // The list now holds the new details, for the next look.
        let changed = try #require(model.approval(shown.key))
        #expect(changed.scopePath == "/administrativeUnits/au-1")
        #expect(await model.decide(changed, approve: true, justification: "") == .noLongerPending)
        #expect(model.accessOutcome == AppModel.noLongerPending)
        try await settle(model)
        await http.on("GET", "roleAssignmentScheduleRequests/filterByCurrentUser(on='approver')", status: 500, body: Data())
        #expect(await model.decide(shown, approve: true, justification: "") == .failed)
        #expect(model.approvalErrors[shown.key]?.hasPrefix("Nothing was sent") == true)
        #expect(await patches(http) == 0)
    }

    @Test func aFailedDecisionSaysWhetherTheRequestIsStillThere() async throws {
        let (model, http) = try await setup([page([row()])], patch: 500)
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first)
        #expect(await model.decide(shown, approve: false, justification: "no") == .failed)
        #expect(model.approvalErrors[shown.key]?.contains("still pending") == true)
        #expect(model.approvals(in: nil).count == 1)
        await http.on("PATCH", "/steps/step-1", status: 204)
        #expect(await model.decide(shown, approve: false, justification: "no") == .submitted)
        #expect(await patches(http) == 2)
    }

    @Test func aDecisionSomeoneElseMadeFirstIsNoSuccess() async throws {
        let (model, _) = try await setup([page([row()]), page([row()]), page([])], patch: 400)
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first)
        #expect(await model.decide(shown, approve: true, justification: "") == .noLongerPending)
        #expect(model.approvals(in: nil).isEmpty && model.approvalErrors.isEmpty)
    }

    @Test func aSecondSubmissionABlankDenialAndAPortalRequestSendNothing() async throws {
        let (model, http) = try await setup([page([row(), row("ext", action: "selfExtend")])])
        defer { cleanup(model) }
        let shown = try #require(model.approvals(in: nil).first { $0.id == "req-1" })
        #expect(await model.decide(shown, approve: false, justification: " \n ") == .failed)
        let extend = try #require(model.approvals(in: nil).first { $0.id == "ext" })
        #expect(!extend.canDecide)
        #expect(await model.decide(extend, approve: true, justification: "") == .failed)
        model.decisionInFlight.insert(shown.key)
        #expect(await model.decide(shown, approve: true, justification: "") == .failed)
        #expect(await patches(http) == 0)
        model.decisionInFlight = []
        async let first = model.decide(shown, approve: true, justification: "")
        async let second = model.decide(shown, approve: true, justification: "")
        #expect(Set(await [first, second]) == [.submitted, .failed])
        #expect(await patches(http) == 1)
    }

    // MARK: Personal requests

    private func own(_ status: String, start: Date) -> [String: Any] {
        ["id": "mine", "status": status, "action": "selfActivate", "roleDefinitionId": "role-def", "directoryScopeId": "/", "targetScheduleId": "sched",
         "createdDateTime": "2026-12-15T09:00:00Z", "scheduleInfo": ["startDateTime": GraphJSON.encoderDateString(start), "expiration": ["type": "afterDuration", "duration": "PT1H"]]]
    }

    private func personal(_ lists: [Data], status: ActiveAssignment.Status, start: Date, cancel: Int = 204) async throws -> (AppModel, StubHTTPClient, AssignmentID) {
        let (model, http) = try await setup([page([])])
        let box = Box(lists)
        await http.on("GET", "roleAssignmentScheduleRequests/filterByCurrentUser(on='principal')") { _ in HTTPResponse(status: 200, body: box.next()) }
        await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: Data(#"{"id":"end","status":"Revoked","roleDefinitionId":"role-def"}"#.utf8))
        await http.on("POST", "/cancel", status: cancel, body: cancel == 204 ? Data() : Data(#"{"error":{"code":"BadRequest","message":"no"}}"#.utf8))
        let a = ActiveAssignment(roleKey: Sample.entraKey, assignmentId: "mine", startDateTime: start, endDateTime: nil, status: status, scheduleId: "sched", activationRequestId: "mine")
        model.active = ActiveStore([a])
        return (model, http, a.id)
    }

    private func posts(_ http: StubHTTPClient) async -> [String] { await http.requests.filter { $0.method == "POST" }.map(\.url.lastPathComponent) }

    @Test func withdrawingChecksTheRequestStillWaits() async throws {
        let (model, http, id) = try await personal([page([own("PendingApproval", start: .now)]), page([])], status: .pendingApproval, start: .now)
        defer { cleanup(model) }
        await model.cancelPending(id)
        #expect(await posts(http) == ["cancel"], "\(model.requestErrors)")
        #expect(model.accessOutcome == "Request withdrawn" && model.active.isEmpty)
    }

    @Test func aGrantFoundWhileWithdrawingIsLeftAloneAndMovesToActive() async throws {
        let (model, http, id) = try await personal([page([own("Provisioned", start: .now.addingTimeInterval(-60))])], status: .pendingApproval, start: .now)
        defer { cleanup(model) }
        let instance: [String: Any] = ["id": "i", "roleAssignmentScheduleId": "sched", "roleDefinitionId": "role-def", "directoryScopeId": "/", "assignmentType": "Activated",
                                       "startDateTime": GraphJSON.encoderDateString(.now), "endDateTime": GraphJSON.encoderDateString(.now.addingTimeInterval(3600))]
        await http.on("GET", "roleAssignmentScheduleInstances", body: page([instance]))
        await model.cancelPending(id)
        #expect(await posts(http).isEmpty)
        #expect(model.accessOutcome == AppModel.noLongerPending)
        try await settle(model)
        // One change of state moves the row, the role and both counts together.
        #expect(model.accessCount(.active) == 1 && model.accessCount(.mine) == 0)
        #expect(model.assignment(for: Sample.entraKey)?.status == .active)
    }

    @Test func aScheduleThatHasStartedIsNeverEnded() async throws {
        let later = Date.now.addingTimeInterval(3600)
        // The clock says it has started: nothing is even asked.
        let (model, http, id) = try await personal([page([])], status: .scheduled, start: .now.addingTimeInterval(-1))
        await model.cancelSchedule(id)
        #expect(await posts(http).isEmpty && model.accessOutcome == AppModel.scheduleStarted)
        cleanup(model)

        // The service says so, between the failed cancel and the fallback that would end the access.
        let (model2, http2, id2) = try await personal([page([own("ScheduleCreated", start: later)]), page([own("Provisioned", start: .now)])], status: .scheduled, start: later, cancel: 400)
        defer { cleanup(model2) }
        let ended = Date.now.addingTimeInterval(3600)
        let instance: [String: Any] = ["id": "i", "roleAssignmentScheduleId": "sched", "roleDefinitionId": "role-def", "directoryScopeId": "/", "assignmentType": "Activated",
                                       "startDateTime": GraphJSON.encoderDateString(.now), "endDateTime": GraphJSON.encoderDateString(ended)]
        let instances = Box([page([]), page([instance])])
        await http2.on("GET", "roleAssignmentScheduleInstances") { _ in HTTPResponse(status: 200, body: instances.next()) }
        await model2.cancelSchedule(id2)
        #expect(await posts(http2) == ["cancel"])
        #expect(model2.accessOutcome == AppModel.scheduleStarted)
    }

    @Test func aScheduleThatRefusesCancelIsEndedOnlyWhileItStillWaits() async throws {
        let later = Date.now.addingTimeInterval(3600)
        let (model, http, id) = try await personal([page([own("ScheduleCreated", start: later)])], status: .scheduled, start: later, cancel: 400)
        defer { cleanup(model) }
        await model.cancelSchedule(id)
        #expect(await posts(http) == ["cancel", "roleAssignmentScheduleRequests"])
        #expect(model.accessOutcome == "Schedule canceled")
        // And the deactivation path takes no schedule at all.
        var a = Sample.assignment(Sample.entraKey); a.status = .scheduled
        model.active = ActiveStore([a])
        guard case .blocked = await model.deactivate(a.id) else { Issue.record("expected a refusal"); return }
        #expect(await posts(http).count == 2)
    }
}

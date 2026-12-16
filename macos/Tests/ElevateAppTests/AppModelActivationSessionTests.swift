import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelActivationSessionTests {
    private let a = Sample.entraKey
    private let b = Sample.azureKey

    private func policy(justification: Bool = false, ticket: Bool = false) -> RolePolicy {
        RolePolicy(defaultDuration: .seconds(3600), maximumDuration: .seconds(4 * 3600), requiresJustification: justification,
                   requiresTicket: ticket, requiresMFA: false, requiresApproval: false)
    }

    private func loadedModel(notifier: any ExpiryNotifying = NoopNotifier(), http: StubHTTPClient = StubHTTPClient(),
                             online: Bool = false) async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, http: http, online: online, notifier: notifier)
        model.roles[Sample.tenantKey] = [
            EligibleRole(key: a, displayName: "Global Reader", source: .discovered, policy: policy()),
            EligibleRole(key: b, displayName: "Owner", source: .discovered, policy: policy()),
        ]
        return model
    }

    // MARK: Lifecycle

    @Test func aSessionStartsFromTheRememberedReasonAndDuration() async {
        let model = await loadedModel()
        model.state.remember(roleKey: a, justification: "on call", duration: .seconds(8 * 3600))
        let session = model.activationSession(for: a)
        #expect(session?.justification == "on call")
        #expect(session?.duration == .seconds(4 * 3600))   // capped at the policy maximum
        #expect(model.activationSession(for: b)?.duration == .seconds(3600))
        cleanup(model)
    }

    @Test func theSameSessionIsReturnedUntilItIsCancelled() async {
        let model = await loadedModel()
        let first = model.activationSession(for: a)
        #expect(first != nil)
        #expect(model.activationSession(for: a) === first)
        model.cancelActivation(a)
        #expect(model.activationSession(for: a) !== first)
        cleanup(model)
    }

    @Test func anUnknownRoleHasNoSessionAndDoesNotExpand() async {
        let model = await loadedModel()
        #expect(model.activationSession(for: Sample.groupKey) == nil)
        model.expandActivation(Sample.groupKey, in: .roleList)
        #expect(model.expandedActivation == nil)
        cleanup(model)
    }

    @Test func expandingAnotherRowCollapsesTheFirstAndKeepsItsDraft() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"
        model.expandActivation(b, in: .roleList)
        #expect(model.expandedActivation == ActivationCardHost(key: b, place: .roleList))
        #expect(model.activationSessions[a]?.justification == "typed")
        cleanup(model)
    }

    @Test func theCardOpensOnlyUnderTheClickedRow() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .activeNow)
        #expect(model.expandedActivation == ActivationCardHost(key: a, place: .activeNow))
        #expect(model.expandedActivation != ActivationCardHost(key: a, place: .roleList))
        #expect(model.activationSessions.count == 1)
        cleanup(model)
    }

    @Test func closingThePanelKeepsTheDraftAndTheExpansion() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"
        model.panelClosed()
        #expect(model.expandedActivation?.key == a)
        #expect(model.activationSessions[a]?.justification == "typed")
        cleanup(model)
    }

    @Test func collapsingKeepsTheSession() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.collapseActivation()
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a] != nil)
        cleanup(model)
    }

    @Test func cancelDropsADraftButNotARunningSession() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.running = true
        model.cancelActivation(a)
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a] != nil)
        model.activationSessions[a]?.running = false
        model.cancelActivation(a)
        #expect(model.activationSessions[a] == nil)
        cleanup(model)
    }

    @Test func escapeCancelsTheCardBeforeAnythingElse() async {
        let model = await loadedModel()
        model.searchQuery = "x"
        model.expandActivation(a, in: .roleList)
        model.activationCardOnScreen = model.expandedActivation
        #expect(model.handleEscape())
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a] == nil)
        #expect(model.searchQuery == "x")
        cleanup(model)
    }

    @Test func enteringSelectModeCollapsesTheCardAndBlocksExpanding() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.selectMode = true
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a] != nil)
        model.expandActivation(a, in: .roleList)
        #expect(model.expandedActivation == nil)
        cleanup(model)
    }

    @Test func aRoleWhoseWindowIsOpenDoesNotExpand() async {
        let model = await loadedModel()
        model.activationWindowsOpen.insert(a)
        model.expandActivation(a, in: .roleList)
        #expect(model.expandedActivation == nil)
        cleanup(model)
    }

    @Test func canSubmitFollowsThePolicyAndTheClock() async {
        let now = Date.now
        let needy = EligibleRole(key: a, displayName: "R", source: .discovered, policy: policy(justification: true, ticket: true))
        let session = ActivationSession(role: needy, duration: .seconds(3600), justification: " ")
        #expect(!session.canSubmit(now: now))
        session.justification = "why"
        #expect(!session.canSubmit(now: now))   // ticket still missing
        session.ticketNumber = "INC-1"
        #expect(session.canSubmit(now: now))
        session.scheduleStart = true
        session.startAt = now.addingTimeInterval(-1)
        #expect(!session.canSubmit(now: now))   // the start slipped into the past
        // An Extend ignores scheduling, and waits for the acknowledgement of exactly the assignment it ends.
        let target = AssignmentID(roleKey: a, instance: "one")
        #expect(!session.canSubmit(extending: target, now: now))
        session.acknowledged = target
        #expect(session.canSubmit(extending: target, now: now))
        #expect(!session.canSubmit(extending: AssignmentID(roleKey: a, instance: "other"), now: now))   // the target changed
        session.duration = .seconds(1800)
        #expect(!session.canSubmit(extending: target, now: now))   // so did the terms
        session.scheduleStart = false
        session.running = true
        #expect(!session.canSubmit(now: now))
    }

    @Test func aRepeatedLocalStartIsRefusedBeforeItIsSent() async {
        let oslo = TimeZone(identifier: "Europe/Oslo")!
        let now = ISO8601DateFormatter().date(from: "2026-10-24T12:00:00Z")!
        let session = ActivationSession(role: EligibleRole(key: a, displayName: "R", source: .discovered, policy: policy()),
                                        duration: .seconds(3600), justification: "why")
        session.scheduleStart = true
        session.startAt = ISO8601DateFormatter().date(from: "2026-10-25T01:30:00Z")!   // 02:30, the second time
        #expect(session.problem(now: now, zone: oslo) == LocalStart.repeated)
        session.startAt = ISO8601DateFormatter().date(from: "2026-10-25T02:30:00Z")!   // 03:30, once only
        #expect(session.problem(now: now, zone: oslo) == nil)
    }

    // MARK: Submit

    /// A Graph that accepts the self-activation of `a`.
    private func acceptingHTTP(delay: Duration? = nil) async -> StubHTTPClient {
        let http = StubHTTPClient()
        let now = ISO8601DateFormatter().string(from: .now)
        let body = Data("""
        {"id":"req-1","targetScheduleId":"s-1","status":"Provisioned","action":"selfActivate","principalId":"user-obj-1",
         "roleDefinitionId":"role-def","directoryScopeId":"/","createdDateTime":"\(now)",
         "scheduleInfo":{"startDateTime":"\(now)","expiration":{"type":"afterDuration","duration":"PT1H","endDateTime":null}}}
        """.utf8)
        await http.on("GET", "/me?", body: Data(#"{"id":"user-obj-1"}"#.utf8))
        if let delay { await http.slow("POST", "roleAssignmentScheduleRequests", delay: delay, body: body) }
        else { await http.on("POST", "roleAssignmentScheduleRequests", status: 201, body: body) }
        return http
    }

    private func succeedingModel(notifier: any ExpiryNotifying = NoopNotifier(), delay: Duration? = nil) async -> (AppModel, StubHTTPClient) {
        let http = await acceptingHTTP(delay: delay)
        let model = await loadedModel(notifier: notifier, http: http, online: true)
        model.activationInEffectHold = 0
        return (model, http)
    }

    @Test func aSuccessfulActivationDropsTheSessionAndCollapsesTheCard() async {
        let (model, _) = await succeedingModel()
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        await model.submitActivation(a, reduceMotion: true)
        #expect(model.activationSessions[a] == nil)
        #expect(model.expandedActivation == nil)
        #expect(model.assignment(for: a)?.status == .active)
        cleanup(model)
    }

    @Test func aFailureKeepsTheCardOpenWithTheDraftAndTheError() async {
        let model = await loadedModel(online: true)
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"
        await model.submitActivation(a, reduceMotion: true)
        let session = model.activationSessions[a]
        #expect(session?.failed == true)
        #expect(session?.running == false)
        #expect(session?.justification == "typed")
        #expect(model.expandedActivation?.key == a)
        cleanup(model)
    }

    @Test func aCollapsedActivationThatFailsDoesNotReExpandOrDisturbAnotherCard() async {
        let model = await loadedModel(online: true)
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        model.expandActivation(b, in: .roleList)
        await model.submitActivation(a, reduceMotion: true)
        #expect(model.expandedActivation == ActivationCardHost(key: b, place: .roleList))
        #expect(model.activationSessions[a]?.failed == true)
        cleanup(model)
    }

    @Test func finishingOffScreenNotifiesSuccessIncluded() async {
        let notifier = RecordingNotifier()
        let (model, _) = await succeedingModel(notifier: notifier)
        model.expandActivation(a, in: .roleList)
        model.panelClosed()
        await model.submitActivation(a, reduceMotion: true)
        #expect(await notifier.notifications.map(\.title) == ["Global Reader"])
        cleanup(model)
    }

    @Test func finishingOnScreenDoesNotNotify() async {
        let notifier = RecordingNotifier()
        let (model, _) = await succeedingModel(notifier: notifier)
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        model.activationCardOnScreen = model.expandedActivation   // what the card reports while it is drawn
        await model.submitActivation(a, reduceMotion: true)
        #expect(await notifier.notifications.isEmpty)
        cleanup(model)
    }

    @Test func aSecondSubmitWhileRunningMakesNoSecondRequest() async {
        let (model, http) = await succeedingModel()
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        async let first: Void = model.submitActivation(a, reduceMotion: true)
        async let second: Void = model.submitActivation(a, reduceMotion: true)
        _ = await (first, second)
        let posts = await http.requests(matching: "roleAssignmentScheduleRequests").filter { $0.method == "POST" }
        #expect(posts.count == 1)
        cleanup(model)
    }

    @Test func submitIsIgnoredWhenNotSubmittable() async {
        let (model, http) = await succeedingModel()
        model.roles[Sample.tenantKey] = [EligibleRole(key: a, displayName: "Global Reader", source: .discovered, policy: policy(justification: true))]
        model.expandActivation(a, in: .roleList)
        await model.submitActivation(a, reduceMotion: true)
        // The launch refresh reads the same collection; only a POST is an activation.
        #expect(await http.requests(matching: "roleAssignmentScheduleRequests").filter { $0.method == "POST" }.isEmpty)
        #expect(model.activationSessions[a]?.result == nil)
        cleanup(model)
    }

    @Test func aRoleActivatedAnotherWayDropsItsDraft() async {
        let (model, _) = await succeedingModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"
        await model.activate([ActivationRequest(roleKey: a, duration: .seconds(3600), justification: "elsewhere")])
        #expect(model.assignment(for: a) != nil)
        #expect(model.activationSessions[a] == nil)
        #expect(model.expandedActivation == nil)
        cleanup(model)
    }

    @Test func aRoleThatLeftTheListLosesItsCardButARunningOneSurvives() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        _ = model.activationSession(for: b)
        model.activationSessions[b]?.running = true
        model.roles[Sample.tenantKey] = []
        model.pruneActivationSessions()
        #expect(model.activationSessions[a] == nil)
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[b] != nil)
        cleanup(model)
    }

    @Test func anAbandonedRunLeavesTheCardUsable() async throws {
        let (model, _) = await succeedingModel(delay: .milliseconds(200))
        model.panelOpened()
        model.expandActivation(a, in: .roleList)
        async let run: Void = model.submitActivation(a, reduceMotion: true)
        try await Task.sleep(for: .milliseconds(50))
        model.configGeneration += 1   // the configuration changed under the run: activate returns nothing
        await run
        let session = model.activationSessions[a]
        #expect(session?.running == false)
        #expect(session?.failed == true)   // it says it did not complete, instead of going back to idle in silence
        #expect(model.expandedActivation?.key == a)
        cleanup(model)
    }

    // MARK: Window

    @Test func openingTheWindowCollapsesTheCardAndKeepsTheSession() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"
        model.activationWindowOpened(a)
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a]?.justification == "typed")
        #expect(model.activationWindowsOpen.contains(a))
        cleanup(model)
    }

    @Test func openingTheWindowLeavesAnotherRolesCardAlone() async {
        let model = await loadedModel()
        model.expandActivation(b, in: .roleList)
        model.activationWindowOpened(a)
        #expect(model.expandedActivation?.key == b)
        cleanup(model)
    }

    @Test func closingTheWindowDropsADraftButNotARunningSession() async {
        let model = await loadedModel()
        model.activationWindowOpened(a)
        _ = model.activationSession(for: a)
        model.activationSessions[a]?.running = true
        model.activationWindowClosed(a)
        #expect(!model.activationWindowsOpen.contains(a))
        #expect(model.activationSessions[a] != nil)
        model.activationSessions[a]?.running = false
        model.activationWindowOpened(a)
        model.activationWindowClosed(a)
        #expect(model.activationSessions[a] == nil)
        cleanup(model)
    }

    @Test func aFailureInTheWindowDoesNotExpandACardOrNotify() async {
        let notifier = RecordingNotifier()
        let model = await loadedModel(notifier: notifier, online: true)
        model.activationWindowOpened(a)
        _ = model.activationSession(for: a)
        await model.submitActivation(a, reduceMotion: true)
        #expect(model.expandedActivation == nil)
        #expect(model.activationSessions[a]?.failed == true)
        #expect(await notifier.notifications.isEmpty)
        cleanup(model)
    }

    // MARK: Review fixes

    /// Extend deactivates first. When the re-activation then fails the role is no longer active, so
    /// the "Active now" row that hosted the card is gone: the card must not count as on screen.
    @Test func aFailedExtendWhoseRowIsGoneClosesTheCardAndNotifies() async {
        let notifier = RecordingNotifier()
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"user-obj-1"}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests") { request in
            let body = String(decoding: request.body ?? Data(), as: UTF8.self)
            return body.contains("selfDeactivate")
                ? HTTPResponse(status: 201, body: Data(#"{"id":"req-2","targetScheduleId":"s-1","status":"Revoked","action":"selfDeactivate","principalId":"user-obj-1","roleDefinitionId":"role-def","directoryScopeId":"/","createdDateTime":"2026-09-04T09:00:00Z","scheduleInfo":{"startDateTime":"2026-09-04T09:00:00Z","expiration":{"type":"afterDuration","duration":"PT1H","endDateTime":null}}}"#.utf8))
                : HTTPResponse(status: 400, body: Data(#"{"error":{"code":"BadRequest","message":"no"}}"#.utf8))
        }
        let model = await loadedModel(notifier: notifier, http: http, online: true)
        model.active[a] = Sample.assignment(a)
        model.panelOpened()
        model.expandActivation(a, in: .activeNow)
        model.activationSessions[a]?.acknowledged = model.active[a]?.id
        await model.submitActivation(a, reduceMotion: true)
        #expect(model.assignment(for: a) == nil)
        guard case .failed(let error) = model.activationSessions[a]?.result else { Issue.record("expected a failure"); return }
        #expect(error.userMessage.contains("Access ended · Replacement failed"))
        #expect(model.activationSessions[a]?.failed == true)
        #expect(model.expandedActivation == nil)
        #expect(await notifier.notifications.count == 1)
        cleanup(model)
    }

    /// The old access was ended and the replacement was refused as not eligible: both are said.
    @Test func aNotEligibleReplacementKeepsAccessEnded() async {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"user-obj-1"}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests") { request in
            let body = String(decoding: request.body ?? Data(), as: UTF8.self)
            return body.contains("selfDeactivate")
                ? HTTPResponse(status: 201, body: Data(#"{"id":"req-2","targetScheduleId":"s-1","status":"Revoked","action":"selfDeactivate","principalId":"user-obj-1","roleDefinitionId":"role-def","directoryScopeId":"/","createdDateTime":"2026-09-04T09:00:00Z","scheduleInfo":{"startDateTime":"2026-09-04T09:00:00Z","expiration":{"type":"afterDuration","duration":"PT1H","endDateTime":null}}}"#.utf8))
                : HTTPResponse(status: 400, body: Data(#"{"error":{"code":"RoleAssignmentRequestNotEligible","message":"no"}}"#.utf8))
        }
        let model = await loadedModel(http: http, online: true)
        model.active[a] = Sample.assignment(a)
        model.panelOpened()
        model.expandActivation(a, in: .activeNow)
        model.activationSessions[a]?.acknowledged = model.active[a]?.id
        await model.submitActivation(a, reduceMotion: true)
        guard case .failed(let error) = model.progress[a] else { Issue.record("expected a failure"); return }
        #expect(error.userMessage.hasPrefix("Access ended · "))
        #expect(error.userMessage.contains("no longer eligible"))
        cleanup(model)
    }

    @Test func anOpenCardWhoseRowIsNotShownNotifies() async {
        let notifier = RecordingNotifier()
        let (model, _) = await succeedingModel(notifier: notifier)
        model.panelOpened()
        model.expandActivation(a, in: .roleList)   // expanded, but filtered or tabbed away: nothing reported it drawn
        await model.submitActivation(a, reduceMotion: true)
        #expect(await notifier.notifications.count == 1)
        cleanup(model)
    }

    @Test func aFailedDraftPrunedOnARefreshLeavesANotice() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.result = .failed(.unexpected(status: 0, body: "You are no longer eligible for this role."))
        model.roles[Sample.tenantKey] = []
        model.pruneActivationSessions(reportingFailures: true)
        #expect(model.activationSessions[a] == nil)
        #expect(model.notice?.contains("Global Reader") == true)
        #expect(model.notice?.contains("no longer eligible") == true)
        cleanup(model)
    }

    @Test func removingATenantDropsItsDraftsAndCard() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        model.removeTenant(Sample.tenantKey)
        #expect(model.activationSessions.isEmpty)
        #expect(model.expandedActivation == nil)
        cleanup(model)
    }

    @Test func expandingADraftMovesAStaleStartForward() async {
        let model = await loadedModel()
        let session = model.activationSession(for: a)
        session?.scheduleStart = true
        session?.startAt = Date.now.addingTimeInterval(-60)
        model.expandActivation(a, in: .roleList)
        #expect((session?.startAt ?? .distantPast) > Date.now)
        cleanup(model)
    }

    @Test func submitDoesNothingOffline() async {
        let http = await acceptingHTTP()
        let model = await loadedModel(http: http)   // offline
        model.expandActivation(a, in: .roleList)
        await model.submitActivation(a, reduceMotion: true)
        #expect(await http.requests(matching: "roleAssignmentScheduleRequests").filter { $0.method == "POST" }.isEmpty)
        #expect(model.activationSessions[a]?.result == nil)
        #expect(model.activationSessions[a]?.running == false)
        cleanup(model)
    }

    // MARK: Code review

    @Test func escapeLeavesAFormThatIsNotOnScreen() async {
        let model = await loadedModel()
        model.searchQuery = "x"
        model.expandActivation(a, in: .roleList)
        model.activationSessions[a]?.justification = "typed"   // the form is open elsewhere, not drawn here
        #expect(model.handleEscape())
        #expect(model.searchQuery.isEmpty)
        #expect(model.activationSessions[a]?.justification == "typed")
        cleanup(model)
    }

    /// Extend deactivates first, which takes the role out of `active`: its row must stay while the form runs.
    @Test func aRunningExtendKeepsItsRowInActiveNow() async {
        let model = await loadedModel()
        let assignment = Sample.assignment(a)
        let session = model.activationSession(for: a)
        session?.extending = assignment
        session?.running = true
        #expect(model.activeRows(in: nil).contains { $0.roleKey == a })
        session?.running = false
        #expect(!model.activeRows(in: nil).contains { $0.roleKey == a })
        cleanup(model)
    }

    @Test func openingAFormAsksForFocusOnce() async {
        let model = await loadedModel()
        model.expandActivation(a, in: .roleList)
        #expect(model.activationSessions[a]?.wantsFocus == true)
        cleanup(model)
    }

    @Test func aRefreshGivesADraftTheRolesNewPolicy() async {
        let model = await loadedModel()
        let session = model.activationSession(for: a)
        session?.duration = .seconds(4 * 3600)
        let stricter = RolePolicy(defaultDuration: .seconds(3600), maximumDuration: .seconds(2 * 3600), requiresJustification: true,
                                  requiresTicket: true, requiresMFA: false, requiresApproval: false)
        model.roles[Sample.tenantKey] = [EligibleRole(key: a, displayName: "Global Reader", source: .discovered, policy: stricter)]
        model.pruneActivationSessions()
        #expect(session?.needsTicket == true)
        #expect(session?.duration == .seconds(2 * 3600))
        cleanup(model)
    }

    // MARK: Activation never ends access

    /// The service answers every request; the test counts what was asked of it.
    private func activeModel(deactivation: Int = 201, activation: String = "Provisioned") async -> (AppModel, StubHTTPClient) {
        let http = StubHTTPClient()
        await http.on("GET", "/me?", body: Data(#"{"id":"user-obj-1"}"#.utf8))
        await http.on("POST", "roleAssignmentScheduleRequests") { request in
            let ending = String(decoding: request.body ?? Data(), as: UTF8.self).contains("selfDeactivate")
            if ending && deactivation != 201 { return HTTPResponse(status: deactivation, body: Data(#"{"error":{"code":"BadRequest","message":"no"}}"#.utf8)) }
            return HTTPResponse(status: 201, body: Data(#"{"id":"req-2","targetScheduleId":"s-2","status":"\#(ending ? "Revoked" : activation)","action":"\#(ending ? "selfDeactivate" : "selfActivate")","principalId":"user-obj-1","roleDefinitionId":"role-def","directoryScopeId":"/","createdDateTime":"2026-09-04T09:00:00Z","scheduleInfo":{"startDateTime":"2026-09-04T09:00:00Z","expiration":{"type":"afterDuration","duration":"PT1H","endDateTime":null}}}"#.utf8))
        }
        let model = await loadedModel(http: http, online: true)
        model.activationInEffectHold = 0
        model.active[a] = Sample.assignment(a)
        return (model, http)
    }

    private func posts(_ http: StubHTTPClient) async -> [String] {
        await http.requests.filter { $0.method == "POST" }.map { String(decoding: $0.body ?? Data(), as: UTF8.self) }
    }

    @Test func noOrdinaryPathTouchesARoleThatIsActiveOrWaiting() async {
        let (model, http) = await activeModel()
        let request = ActivationRequest(roleKey: a, duration: .seconds(3600), justification: "again")
        for status in [ActiveAssignment.Status.active, .pendingApproval, .pendingProvisioning, .scheduled] {
            var current = Sample.assignment(a)
            current.status = status
            model.active.replace(a, with: [current])
            #expect(await model.activate([request, request]).isEmpty)
            #expect(await model.activate([request], profileRunId: UUID()).isEmpty)
            #expect(await model.quickActivate(a) == false)   // the caller opens the form instead
            // The form, sent without the acknowledgement: Return, a double click, a retry.
            model.expandActivation(a, in: .activeNow)
            await model.submitActivation(a, reduceMotion: true)
            await model.submitActivation(a, reduceMotion: true)
            model.cancelActivation(a)
        }
        #expect(await posts(http).isEmpty)
        #expect(model.active.instances(for: a).count == 1)
        cleanup(model)
    }

    @Test func aRoleThatBecameActiveDuringReviewIsLeftOutAndItsSiblingSent() async {
        let (model, http) = await activeModel()
        let outcomes = await model.activate([ActivationRequest(roleKey: a, duration: .seconds(3600), justification: "j"),
                                             ActivationRequest(roleKey: b, duration: .seconds(3600), justification: "j")])
        #expect(outcomes.map(\.roleKey) == [b])
        #expect(await posts(http).allSatisfy { !$0.contains("selfDeactivate") })
        #expect(model.activationSkipReason(a) == "Already active")
        #expect(model.assignment(for: a)?.status == .active)
        cleanup(model)
    }

    @Test func anExtensionEndsOnlyTheAssignmentThatWasConfirmed() async {
        let (model, http) = await activeModel()
        let request = ActivationRequest(roleKey: a, duration: .seconds(3600), justification: "again")
        // A different instance, an expired one and another role's id: nothing is ended.
        await model.extend(request, replacing: AssignmentID(roleKey: a, instance: "someone-else"))
        guard case .failed(let error) = model.progress[a] else { Issue.record("expected a refusal"); return }
        #expect(error.userMessage == AppModel.extensionTargetChanged)
        await model.extend(request, replacing: AssignmentID(roleKey: b, instance: model.active[a]!.id.instance))
        model.active.replace(a, with: [Sample.assignment(a, ends: Date().addingTimeInterval(-1))])
        await model.extend(request, replacing: model.active[a]!.id)
        #expect(await posts(http).isEmpty)
        #expect(model.active.instances(for: a).count == 1)

        model.active.replace(a, with: [Sample.assignment(a)])
        let outcomes = await model.extend(request, replacing: model.active[a]!.id)
        #expect(outcomes.count == 1)
        let sent = await posts(http)
        #expect(sent.count == 2)
        #expect(sent[0].contains("selfDeactivate") && !sent[1].contains("selfDeactivate"))
        cleanup(model)
    }

    @Test func whenTheRemovalFailsNoReplacementIsRequested() async {
        let (model, http) = await activeModel(deactivation: 400)
        model.panelOpened()
        model.expandActivation(a, in: .activeNow)
        model.activationSessions[a]?.acknowledged = model.active[a]?.id
        await model.submitActivation(a, reduceMotion: true)
        #expect(await posts(http).count == 1)
        #expect(model.assignment(for: a)?.status == .active)
        guard case .failed(let error) = model.activationSessions[a]?.result else { Issue.record("expected a failure"); return }
        #expect(error.userMessage.contains("Could not end access"))
        #expect(error.userMessage.contains("No replacement was requested"))
        // The acknowledgement was for that attempt: trying again asks again.
        #expect(model.activationSessions[a]?.acknowledged == nil)
        cleanup(model)
    }

    @Test func aReplacementThatWaitsForApprovalSaysTheAccessEnded() async {
        let (model, _) = await activeModel(activation: "PendingApproval")
        let old = model.active[a]!
        await model.extend(ActivationRequest(roleKey: a, duration: .seconds(3600), justification: "again"), replacing: old.id)
        #expect(model.active.instances(for: a).map(\.status) == [.pendingApproval])
        #expect(model.notice?.contains("access ended") == true)
        #expect(model.notice?.contains("awaiting approval") == true)
        cleanup(model)
    }

    @Test func cancellingARequestNeverTargetsAnActiveAssignment() async {
        let (model, http) = await activeModel()
        await model.cancelPending(model.active[a]!.id)
        await model.cancelPending(AssignmentID(roleKey: a, instance: "gone"))
        #expect(await http.requests.filter { $0.method == "POST" }.isEmpty)
        #expect(model.assignment(for: a)?.status == .active)
        cleanup(model)
    }
}

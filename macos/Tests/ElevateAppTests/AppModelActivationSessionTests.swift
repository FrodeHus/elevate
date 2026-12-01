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
        #expect(!session.canSubmit(isExtend: false, now: now))
        session.justification = "why"
        #expect(!session.canSubmit(isExtend: false, now: now))   // ticket still missing
        session.ticketNumber = "INC-1"
        #expect(session.canSubmit(isExtend: false, now: now))
        session.scheduleStart = true
        session.startAt = now.addingTimeInterval(-1)
        #expect(!session.canSubmit(isExtend: false, now: now))   // the start slipped into the past
        #expect(session.canSubmit(isExtend: true, now: now))     // scheduling is ignored on an Extend
        session.scheduleStart = false
        session.running = true
        #expect(!session.canSubmit(isExtend: false, now: now))
    }
}

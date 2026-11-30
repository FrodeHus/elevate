import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelProfileRunTests {
    private func loadedModel(notifier: any ExpiryNotifying = NoopNotifier()) async -> (AppModel, UUID) {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, notifier: notifier)
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Global Reader")]
        let profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!
        return (model, profile.id)
    }

    @Test func aSessionPlansTheProfileAndPrefillsTheReason() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        #expect(session.items.count == 1)
        #expect(session.justification == (model.profile(id: id)?.lastJustification ?? ""))
        #expect(model.runSession(for: id) === session)
        cleanup(model)
    }

    @Test func rowsPlannedDuringARefreshArePlannedAgainWhenItEnds() async {
        let (model, id) = await loadedModel()
        let known = model.roles[Sample.tenantKey]
        model.roles[Sample.tenantKey] = nil
        model.busy.insert(Sample.tenantKey)
        let session = model.runSession(for: id)
        #expect(session.items.map(\.disposition) == [.notLoaded])
        #expect(!session.canSubmit)
        model.busy.remove(Sample.tenantKey)
        model.roles[Sample.tenantKey] = known
        model.replanUnloadedRows(Sample.tenantKey)
        #expect(session.items.map(\.disposition) == [.activate])
        cleanup(model)
    }

    @Test func aRefreshEndingLeavesNoRowLoading() async {
        let (model, id) = await loadedModel()
        model.roles[Sample.tenantKey] = nil
        model.busy.insert(Sample.tenantKey)
        let session = model.runSession(for: id)
        model.busy.remove(Sample.tenantKey)
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(!session.items.contains { $0.disposition == .notLoaded })
        cleanup(model)
    }

    @Test func aTenantNothingIsReadingIsNotLoading() async {
        let (model, id) = await loadedModel()
        model.roles[Sample.tenantKey] = nil
        #expect(model.plan(for: id).map(\.disposition) == [.notEligible])
        cleanup(model)
    }

    @Test func aShortcutRunOpensTheDialogWhenATenantWasNeverRead() async {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, online: true)
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Global Reader")]
        let unread = Sample.key(.entraDirectory(roleDefinitionId: "other", directoryScopeId: "/"), tenantId: "tenant-2")
        var profile = model.saveProfile(name: "Ops", keys: [Sample.entraKey, unread])!
        profile.lastJustification = "INC-1"
        model.state.upsertProfile(profile)
        #expect(await model.quickRun(profileId: profile.id) == false)
        #expect(model.active.isEmpty)
        cleanup(model)
    }

    @Test func uncheckingAnEntryRemovesItFromToActivate() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        #expect(session.toActivate.count == 1)
        session.excluded.insert(Sample.entraKey)
        #expect(session.toActivate.isEmpty)
        cleanup(model)
    }

    @Test func leavingAnUnstartedDraftDropsIt() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        #expect(model.runSessions[id] != nil)
        model.select(.allTenants)
        #expect(model.runSessions[id] == nil)
        cleanup(model)
    }

    @Test func progressReachesTheRowsOfARunningSessionOnly() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        model.progress[Sample.entraKey] = .failed(.unexpected(status: 0, body: "x"))
        #expect(session.rowResults.isEmpty)
        session.running = true
        model.progress[Sample.entraKey] = .failed(.unexpected(status: 0, body: "x"))
        #expect(session.rowResults[Sample.entraKey] != nil)
        cleanup(model)
    }

    @Test func aDraftSurvivesThePanelClosing() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        model.runSession(for: id).justification = "deploy"
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        #expect(model.runSession(for: id).justification == "deploy")
        cleanup(model)
    }

    @Test func aRunningSessionSurvivesLeavingAndReopens() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        model.runSession(for: id).running = true
        model.select(.allTenants)
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        cleanup(model)
    }

    @Test func unseenResultsReopenOnTheProfile() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        session.finished = true
        model.select(.allTenants)
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        #expect(session.resultsSeen == false)
        cleanup(model)
    }

    private func expiredActivation() -> ActivationOutcome.Result {
        .activated(ActiveAssignment(roleKey: Sample.entraKey, assignmentId: nil, startDateTime: .now.addingTimeInterval(-7200),
                                    endDateTime: .now.addingTimeInterval(-3600), status: .active))
    }

    @Test func unseenResultsOfExpiredActivationsReplanOnReopen() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = expiredActivation()
        // Still in `active`: the lapse sweep has a grace period and may not have run yet.
        if case .activated(let lapsed) = expiredActivation() { model.active[Sample.entraKey] = lapsed }
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        #expect(session.finished == false)
        #expect(session.items.map(\.disposition) == [.activate])
        #expect(session.rowResults.isEmpty)
        cleanup(model)
    }

    @Test func expiredUnseenResultsDoNotPullThePanelBackToTheProfile() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = expiredActivation()
        model.select(.allTenants)
        model.panelOpened()
        #expect(model.panelSelection == .allTenants)
        #expect(model.runSessions[id] == nil)
        cleanup(model)
    }

    private func liveResult(_ status: ActiveAssignment.Status = .active, startedAgo: TimeInterval = 3600, endsIn: TimeInterval = 3600) -> ActiveAssignment {
        ActiveAssignment(roleKey: Sample.entraKey, assignmentId: nil, startDateTime: .now.addingTimeInterval(-startedAgo),
                         endDateTime: .now.addingTimeInterval(endsIn), status: status)
    }

    @Test func unseenResultsOfARoleDeactivatedEarlyReplanOnReopen() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = .activated(liveResult())   // an hour old, not in `active` any more
        model.panelClosed()
        model.panelOpened()
        #expect(session.finished == false)
        #expect(session.rowResults.isEmpty)
        cleanup(model)
    }

    @Test func freshResultsNotYetListedAsActiveAreKept() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = .activated(liveResult(startedAgo: 30))
        model.panelClosed()
        model.panelOpened()
        #expect(session.finished)
        #expect(session.rowResults.count == 1)
        cleanup(model)
    }

    @Test func scheduledResultsPastTheirWindowReplanOnReopen() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = .scheduled(liveResult(.scheduled, startedAgo: 7200, endsIn: -3600))
        model.panelClosed()
        model.panelOpened()
        #expect(session.finished == false)
        cleanup(model)
    }

    @Test func anUnreadFailureOutlivesTheStaleRowsBesideIt() async {
        let (model, id) = await loadedModel()
        let failedKey = Sample.azureKey
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = expiredActivation()
        session.rowResults[failedKey] = .failed(.consentRequired)
        model.progress[Sample.entraKey] = expiredActivation()
        model.select(.allTenants)
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        #expect(session.finished)
        #expect(session.rowResults.keys.map { $0 } == [failedKey])
        #expect(model.progress[Sample.entraKey] == nil)
        cleanup(model)
    }

    @Test func aSelectedFailureSessionShowsItsStaleRowsAsTheyAreNow() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = expiredActivation()
        session.rowResults[Sample.azureKey] = .failed(.consentRequired)
        model.active[Sample.entraKey] = liveResult(startedAgo: 60)   // activated again since
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        #expect(session.finished)
        #expect(session.items.map(\.disposition) == [.alreadyActive])
        cleanup(model)
    }

    @Test func anUnselectedSessionOfARoleDeactivatedEarlyIsDropped() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = .activated(liveResult())
        model.select(.allTenants)
        model.panelOpened()
        #expect(model.panelSelection == .allTenants)
        #expect(model.runSessions[id] == nil)
        cleanup(model)
    }

    @Test func aPendingRequestThatLeftTheActiveListReplansOnReopen() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        session.rowResults[Sample.entraKey] = .pendingApproval(liveResult(.pendingApproval))
        model.panelClosed()
        model.panelOpened()
        #expect(session.finished == false)
        cleanup(model)
    }

    @Test func aRoleEndedByDeactivateProfileIsStaleAtOnce() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        let session = model.runSession(for: id)
        session.finished = true
        let fresh = liveResult(startedAgo: 30)
        session.rowResults[Sample.entraKey] = .activated(fresh)
        model.state.profileRuns = [ProfileRun(profileId: id, profileName: "Ops", entries: [.init(assignment: fresh, displayName: "Reader", completed: true)])]
        model.panelClosed()
        model.panelOpened()
        #expect(session.finished == false)
        cleanup(model)
    }

    @Test func seenResultsDoNotReopen() async {
        let (model, id) = await loadedModel()
        model.panelOpened()
        model.showProfile(id)
        model.runSession(for: id).finished = true
        model.markRunSeen(id)
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .allTenants)
        #expect(model.runSessions[id] == nil)
        cleanup(model)
    }

    // The activation itself fails (no stubbed service), which still ends the run and reports it.
    @Test func aRunThatEndsWithThePanelClosedNotifies() async {
        let notifier = RecordingNotifier()
        let (model, id) = await loadedModel(notifier: notifier)
        model.showProfile(id)
        model.runSession(for: id).justification = "because"
        model.panelClosed()
        await model.submitRun(id)
        #expect(model.runSessions[id]?.finished == true)
        let titles = await notifier.notifications.map(\.title)
        #expect(titles == ["Ops"])
        cleanup(model)
    }

    @Test func aRunThatEndsWithThePanelOpenDoesNotNotify() async {
        let notifier = RecordingNotifier()
        let (model, id) = await loadedModel(notifier: notifier)
        model.showProfile(id)
        model.runSession(for: id).justification = "because"
        model.panelOpened()
        await model.submitRun(id)
        #expect(model.runSessions[id]?.finished == true)
        #expect(await notifier.notifications.isEmpty)
        cleanup(model)
    }

    @Test func resultsFinishedWithThePanelClosedAreNotSeenUntilThePanelReopensOnThem() async {
        let (model, id) = await loadedModel()
        model.panelOpened()
        model.showProfile(id)
        model.panelClosed()
        model.runSession(for: id).finished = true
        model.markRunSeen(id)   // a view that stayed alive in the closed panel
        #expect(model.runSession(for: id).resultsSeen == false)
        model.panelOpened()
        #expect(model.panelSelection == .profile(id))
        model.markRunSeen(id)
        #expect(model.runSession(for: id).resultsSeen)
        model.panelClosed()
        model.panelOpened()
        #expect(model.panelSelection == .allTenants)
        cleanup(model)
    }

    @Test func aRunWindowRunMarksResultsSeenAndDoesNotNotifyWithThePanelClosed() async {
        let notifier = RecordingNotifier()
        let (model, id) = await loadedModel(notifier: notifier)
        model.runWindowsOpen.insert(id)
        model.runSession(for: id).justification = "because"
        model.panelClosed()
        await model.submitRun(id)
        #expect(model.runSessions[id]?.finished == true)
        #expect(await notifier.notifications.isEmpty)
        model.markRunSeen(id)
        #expect(model.runSession(for: id).resultsSeen)
        cleanup(model)
    }

    @Test func anOpenRunWindowKeepsItsSessionWhenThePanelLeavesOrReopens() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        model.runWindowsOpen.insert(id)
        let session = model.runSession(for: id)
        model.select(.allTenants)
        #expect(model.runSessions[id] === session)
        model.showProfile(id)
        session.finished = true
        session.resultsSeen = true
        model.panelClosed()
        model.panelOpened()
        #expect(model.runSessions[id] === session)
        cleanup(model)
    }

    @Test func closingTheRunWindowDropsADraftButKeepsUnseenResults() async {
        let (model, id) = await loadedModel()
        model.runWindowsOpen.insert(id)
        let session = model.runSession(for: id)
        model.runWindowClosed(id)
        #expect(model.runSessions[id] == nil)
        #expect(!model.runWindowsOpen.contains(id))

        model.runSessions[id] = session
        session.finished = true
        model.runWindowClosed(id)
        #expect(model.runSessions[id] === session)
        cleanup(model)
    }

    @Test func deletingTheShownProfileClearsSelectionAndSession() async {
        let (model, id) = await loadedModel()
        model.showProfile(id)
        model.runSession(for: id).running = true
        model.deleteProfile(id: id)
        #expect(model.selectedProfile == nil)
        #expect(model.runSessions[id] == nil)
        #expect(model.panelSelection == .allTenants)
        cleanup(model)
    }

    @Test func showingAFinishedProfileAgainStartsAFreshPlan() async {
        let (model, id) = await loadedModel()
        let session = model.runSession(for: id)
        session.finished = true
        session.excluded.insert(Sample.entraKey)
        model.showProfile(id)
        #expect(model.runSession(for: id).finished == false)
        #expect(model.runSession(for: id).excluded.isEmpty)
        cleanup(model)
    }

    private func managedModel() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant(tenantId: AppModelManagedProfilesTests.tenantId)]
        let values: [String: Any] = ["ManagedProfiles": AppModelManagedProfilesTests.document()]
        let model = await makeModel(state: state, managed: ManagedConfiguration.load(from: DictionaryManagedSource(values)))
        model.roles[AppModelManagedProfilesTests.tenantKey] = [Sample.role(AppModelManagedProfilesTests.entraKey, name: "Global Reader")]
        return model
    }

    @Test func aManagedProfileWhoseRolesAreLoadingKeepsItsDraftAcrossReopen() async {
        let model = await managedModel()
        let id = AppModelManagedProfilesTests.managedId
        model.showProfile(id)
        model.runSession(for: id).justification = "deploy"
        // A refresh is under way: no eligible roles are known for now.
        model.roles = [:]
        model.panelClosed()
        model.panelOpened()
        #expect(model.selectedProfile == id)
        #expect(model.runSessions[id]?.justification == "deploy")
        cleanup(model)
    }

    @Test func aManagedProfileRemovedFromTheDocumentLosesSessionAndSelection() async {
        let model = await managedModel()
        let id = AppModelManagedProfilesTests.managedId
        model.showProfile(id)
        model.inlineProfileSet = .empty
        model.panelClosed()
        model.panelOpened()
        #expect(model.selectedProfile == nil)
        #expect(model.runSessions[id] == nil)
        cleanup(model)
    }
}

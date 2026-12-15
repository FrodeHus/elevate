import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelSelectionTests {
    private func selectedModel() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        model.roles[Sample.tenantKey] = [
            Sample.role(Sample.entraKey, name: "Global Reader"),
            Sample.role(Sample.azureKey, name: "Owner"),
            Sample.role(Sample.groupKey, name: "Platform Admins"),
        ]
        model.selectMode = true
        model.toggleSelection(Sample.entraKey)
        model.toggleSelection(Sample.azureKey)
        model.toggleSelection(Sample.groupKey)
        return model
    }

    @Test func selectionSurvivesATabChangeAndASearchChange() async {
        let model = await selectedModel()
        #expect(model.selectionCount == 3)

        model.panelTab = .azure
        #expect(model.selectionCount == 3)   // a profile may span tabs

        model.searchQuery = "owner"
        #expect(model.selectionCount == 3)   // a search only hides rows
        model.searchQuery = ""
        #expect(model.selectionCount == 3)
        cleanup(model)
    }

    @Test func selectionBreakdownCountsEachKind() async {
        let model = await selectedModel()
        let breakdown = model.selectionBreakdown
        #expect(breakdown.entra == 1)
        #expect(breakdown.azure == 1)
        #expect(breakdown.groups == 1)
        #expect(model.selectionNoun == "item")

        model.toggleSelection(Sample.entraKey)
        model.toggleSelection(Sample.azureKey)
        #expect(model.selectionBreakdown == (0, 0, 1, 0))
        #expect(model.selectionNoun == "group")
        cleanup(model)
    }

    @Test func leavingSelectModeClearsTheSelection() async {
        let model = await selectedModel()
        model.selectMode = false
        #expect(model.selection.isEmpty)
        cleanup(model)
    }

    // MARK: Acceptance fixture (handoff §5)

    private enum Fx {
        static let lab = TenantKey(identityId: "sam", tenantId: "reothor-lab")
        static let lyse = TenantKey(identityId: "ops", tenantId: "lyse")
        static func azure(_ sub: String, _ role: String, rg: String? = nil) -> RoleKey {
            Sample.key(.azureResource(scope: "/subscriptions/\(sub)" + (rg.map { "/resourceGroups/\($0)" } ?? ""), roleDefinitionId: role),
                       identityId: "sam", tenantId: "reothor-lab")
        }
        static let prodOwner = azure("prod", "owner"), prodContributor = azure("prod", "contributor")
        static let prodReader = azure("prod", "reader", rg: "RG-Networking")
        static let devOwner = azure("dev", "owner"), devReader = azure("dev", "reader")
        static let secAdmin = Sample.key(.entraDirectory(roleDefinitionId: "sec-admin", directoryScopeId: "/"), identityId: "ops", tenantId: "lyse")
    }

    private func fixture() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity("sam"), Sample.identity("ops")]
        state.tenants = [Sample.tenant(identityId: "sam", tenantId: "reothor-lab", name: "Reothor Lab"),
                         Sample.tenant(identityId: "ops", tenantId: "lyse", name: "Lyse AS")]
        let model = await makeModel(state: state)
        model.roles[Fx.lab] = [
            Sample.role(Fx.prodOwner, name: "Owner"), Sample.role(Fx.prodContributor, name: "Contributor"),
            Sample.role(Fx.prodReader, name: "Reader"), Sample.role(Fx.devOwner, name: "Owner"), Sample.role(Fx.devReader, name: "Reader"),
        ]
        model.roles[Fx.lyse] = [Sample.role(Fx.secAdmin, name: "Security Administrator")]
        model.active.upsert(Sample.assignment(Fx.prodOwner, ends: .now.addingTimeInterval(2 * 3600 + 900)))
        model.active.upsert(Sample.assignment(Fx.devOwner, ends: .now.addingTimeInterval(3 * 3600 + 1200)))
        return model
    }

    @Test func fixtureCountsReviewAndActionSets() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.select(.tenant(Fx.lyse))
        model.selectMode = true
        model.toggleSelection(Fx.secAdmin)
        model.select(.tenant(Fx.lab))
        model.toggleSelection(Fx.prodOwner)
        model.toggleSelection(Fx.prodContributor)

        var summary = model.selectionSummary
        #expect(summary.text == "3 selected · 2 ready to activate · 1 already active")
        #expect(summary.offscreenText == "1 selected in another tenant")

        model.searchQuery = "Contributor"
        summary = model.selectionSummary
        #expect(summary.selected - summary.hidden == 1)
        #expect(summary.hidden == 2)
        #expect(summary.offscreenText == "1 selected in other tenants · 1 hidden by search or filters")
        model.searchQuery = ""

        model.reviewingSelection = true
        #expect(model.panelContent == .reviewSelection)
        #expect(model.reviewGroups.map(\.tenant) == [Fx.lab, Fx.lyse])
        #expect(model.reviewGroups.map(\.keys) == [[Fx.prodOwner, Fx.prodContributor], [Fx.secAdmin]])
        #expect(model.selectionState(Fx.prodOwner) == .active)

        // Save takes all three, the active Owner included; activation skips it.
        #expect(Set(model.selectionToSave) == [Fx.prodOwner, Fx.prodContributor, Fx.secAdmin])
        #expect(Set(model.selectionToActivate) == [Fx.prodContributor, Fx.secAdmin])

        // Save as profile from the review page: Back returns to the review page, checks kept.
        model.openSelectionStep(.saveProfile)
        #expect(model.panelContent == .reviewSelection)
        #expect(model.handleEscape())
        #expect(model.selectionStep == nil)
        #expect(model.panelContent == .reviewSelection)

        // Back restores the list with the selection as it was.
        #expect(model.handleEscape())
        #expect(model.panelContent == .tenant(Fx.lab))
        #expect(model.selection.count == 3)

        // From the list, Back returns to the list in one step.
        model.openSelectionStep(.saveProfile)
        #expect(model.selectionStep == .saveProfile)
        #expect(model.handleEscape())
        #expect(model.panelContent == .tenant(Fx.lab))
        #expect(model.selection.count == 3)
        // Saving from the step leaves select mode and the step with it.
        model.openSelectionStep(.saveProfile)

        #expect(model.saveSelectedProfile(name: "Fixture", keys: model.selectionToSave) == nil)
        let saved = model.profiles.first { $0.name == "Fixture" }
        #expect(Set(saved?.entries.map(\.roleKey) ?? []) == [Fx.prodOwner, Fx.prodContributor, Fx.secAdmin])
        #expect(model.inFlight.isEmpty)   // saving never starts an activation
        #expect(!model.selectMode)
        #expect(model.selectionStep == nil)
    }

    @Test func theActivationStepKeepsItsResultsUntilClosed() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.select(.tenant(Fx.lab))
        model.selectMode = true
        model.toggleSelection(Fx.prodOwner)
        model.toggleSelection(Fx.prodContributor)

        // Before a run, Back returns to the list with both checks.
        model.openSelectionStep(.activate)
        #expect(model.panelContent == .reviewSelection)
        #expect(model.handleEscape())
        #expect(model.panelContent == .tenant(Fx.lab))
        #expect(model.selection.count == 2)

        // A run from the step leaves select mode only when the step is closed.
        model.openSelectionStep(.activate)
        model.selectionStepBusy = true
        model.selectionStepFinished = true
        _ = await model.activate([ActivationRequest(roleKey: Fx.prodContributor, duration: .seconds(3600), justification: "j")])
        #expect(model.selectMode)
        #expect(model.selectionStep == .activate)
        // Back waits while the step is sending.
        #expect(model.handleEscape())
        #expect(model.selectionStep == .activate)
        // So do the sidebar and opening the step again: nothing is sent twice.
        model.select(.tenant(Fx.lab))
        #expect(model.panelContent == .reviewSelection && model.selectionStep == .activate)
        model.bulkRun.submitted = [Fx.prodContributor]
        model.openSelectionStep(.activate)
        #expect(model.selectionStepBusy && model.bulkRun.submitted == [Fx.prodContributor])
        model.selectionStepBusy = false
        #expect(model.handleEscape())
        #expect(!model.selectMode)
        #expect(model.selection.isEmpty)
        #expect(model.panelContent == .tenant(Fx.lab))

        // Without the step, a run ends select mode as before.
        model.selectMode = true
        model.toggleSelection(Fx.prodContributor)
        _ = await model.activate([ActivationRequest(roleKey: Fx.prodContributor, duration: .seconds(3600), justification: "j")])
        #expect(!model.selectMode)
    }

    @Test func onlyActiveRolesCanBeSavedButNotActivated() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.selectMode = true
        model.toggleSelection(Fx.prodOwner)
        model.toggleSelection(Fx.devOwner)
        #expect(model.selection == [Fx.prodOwner, Fx.devOwner])   // two subscriptions, two keys
        #expect(model.selectionToActivate.isEmpty)
        #expect(model.selectionToSave.count == 2)
        #expect(model.selectionSummary.text == "2 selected · 0 ready to activate · 2 already active")
    }

    @Test func eachAssignmentStateSavesAndActivatesAsTheTableSays() async {
        let model = await fixture()
        defer { cleanup(model) }
        func put(_ key: RoleKey, _ status: ActiveAssignment.Status) {
            model.active.upsert(ActiveAssignment(roleKey: key, assignmentId: "x-\(key)", startDateTime: .now, endDateTime: nil, status: status))
        }
        put(Fx.prodContributor, .scheduled)
        put(Fx.prodReader, .pendingApproval)
        put(Fx.devReader, .failed("nope"))
        // An assignment with no eligibility behind it: listed, never selectable.
        let activeOnly = Fx.azure("prod", "permanent")
        put(activeOnly, .active)
        model.selectMode = true
        for key in [Fx.prodContributor, Fx.prodReader, Fx.devReader, activeOnly] { model.toggleSelection(key) }
        #expect(model.selection == [Fx.prodContributor, Fx.prodReader, Fx.devReader])
        #expect(model.selectionToActivate == [Fx.devReader])   // only the failed one is tried again
        #expect(model.selectionSummary.waiting == 2)
    }

    @Test func aStaleRefreshKeepsTheEntryAndBlocksBothActionsUntilRemoved() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.selectMode = true
        model.toggleSelection(Fx.prodContributor)
        model.toggleSelection(Fx.secAdmin)
        model.roles[Fx.lab]?.removeAll { $0.key == Fx.prodContributor }   // the refresh no longer lists it
        #expect(model.selection.contains(Fx.prodContributor))
        #expect(model.selectionState(Fx.prodContributor) == .unavailable)
        #expect(model.selectionBlocked)
        #expect(model.selectionToActivate.isEmpty)
        model.toggleSelection(Fx.prodContributor)   // removal is always allowed
        #expect(!model.selectionBlocked)
        #expect(model.selectionToActivate == [Fx.secAdmin])
    }

    @Test func removingATenantOrAccountDropsItsSelection() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.selectMode = true
        model.toggleSelection(Fx.prodContributor)
        model.toggleSelection(Fx.secAdmin)
        model.forgetTenant(Fx.lab)
        #expect(model.selection == [Fx.secAdmin])
        model.forgetIdentity("ops")
        #expect(model.selection.isEmpty)
    }

    @Test func doneAndEscapeAskBeforeDiscardingASelection() async {
        let model = await fixture()
        defer { cleanup(model) }
        model.selectMode = true
        model.leaveSelectMode()
        #expect(!model.selectMode)   // nothing checked: nothing to ask
        model.selectMode = true
        model.toggleSelection(Fx.prodContributor)
        #expect(model.handleEscape())
        #expect(model.selectMode && model.confirmingDiscardSelection)
        #expect(model.selection == [Fx.prodContributor])
    }
}

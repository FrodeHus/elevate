import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// The Known roles page over a manual-roles tenant: its draft, its Back steps and what it saves.
@MainActor
struct AppModelKnownRolesTests {
    @Test func theDraftStartsFromWhatIsSavedAndSavesOnlyFilledRows() async {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        state.manualRoles = [ManualRole(tenantKey: Sample.tenantKey, scope: .entraDirectory(roleDefinitionId: "t-1", directoryScopeId: "/"), displayName: "Reader")]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        model.openKnownRoles(Sample.tenantKey)
        #expect(model.panelContent == .knownRoles(Sample.tenantKey))
        #expect(model.knownRolesDraft?.entra == ["t-1"])
        model.knownRolesDraft?.azure = [.init(scope: " /subscriptions/1 ", roleName: "Owner"), .init(scope: "", roleName: "Reader")]
        model.knownRolesDraft?.groups = [.init(groupId: "g-1"), .init(groupId: "  ")]
        #expect(model.knownRolesDraft?.count == 3)
        model.saveKnownRoles(catalogue: [])
        #expect(model.knownRolesDraft == nil && model.panelContent == .tenant(Sample.tenantKey))
        let saved = model.manualRoles(for: Sample.tenantKey)
        #expect(saved.map(\.displayName) == ["Reader", "Owner", "g-1"])
        #expect(saved.contains { $0.scope == .azureResource(scope: "/subscriptions/1", roleDefinitionId: "Owner") })
    }

    @Test func escapeClearsTheSearchThenLeavesWithoutSaving() async {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        model.openKnownRoles(Sample.tenantKey)
        model.knownRolesDraft?.entra = ["t-9"]
        model.knownRolesDraft?.search = "admin"
        #expect(model.handleEscape())
        #expect(model.knownRolesDraft?.search == "" && model.panelContent == .knownRoles(Sample.tenantKey))
        #expect(model.handleEscape())
        #expect(model.panelContent == .tenant(Sample.tenantKey))
        #expect(model.manualRoles(for: Sample.tenantKey).isEmpty)
        // The panel closing and reopening keeps an open page and its draft.
        model.openKnownRoles(Sample.tenantKey)
        model.knownRolesDraft?.entra = ["t-9"]
        model.panelClosed(); model.panelOpened()
        #expect(model.panelContent == .knownRoles(Sample.tenantKey) && model.knownRolesDraft?.entra == ["t-9"])
    }
}

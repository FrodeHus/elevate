import SwiftUI
import ElevateCore

struct RouteWindow: View {
    let route: PanelRoute

    var body: some View {
        switch route {
        case .activate(let keys): ActivationView(keys: keys)
        case .configureRoles(let tenantKey): ConfigureRolesView(tenantKey: tenantKey)
        case .changeRegistration(let identityId): ChangeRegistrationView(identityId: identityId)
        case .addAccount: AddAccountView()
        case .runProfile(let id): RunProfileView(profileId: id)
        case .deactivateProfile(let id): DeactivateProfileWindow(profileId: id)
        case .manageProfiles: ManageProfilesView()
        }
    }
}

/// The deactivation page in a window of its own, for the profile manager until it moves into the panel.
private struct DeactivateProfileWindow: View {
    @Environment(\.dismiss) private var dismiss
    let profileId: UUID

    var body: some View {
        DeactivateProfileView(profileId: profileId) { dismiss() }
            .frame(width: 620, height: 520)
            .navigationTitle("Deactivate roles")
    }
}

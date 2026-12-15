import Foundation
import ElevateCore

/// What the sidebar has selected.
enum PanelSelection: Hashable {
    case allTenants
    case tenant(TenantKey)
    case profile(UUID)
    case settings
}

/// The access packages view's tabs; held by the model so the list comes back on the same tab after the request form.
enum AccessPackageTab: String, CaseIterable, Identifiable {
    case available = "Available", requested = "Requested", assigned = "Assigned", declined = "Declined"
    var id: String { rawValue }
}

/// What the main view shows for the current state.
enum PanelContent: Hashable {
    case home
    case roleList
    /// Every checked role, grouped by account and tenant, before saving or activating.
    case reviewSelection
    case tenant(TenantKey)
    case profile(UUID)
    case accessPackages(TenantKey)
    case requestPackage(TenantKey, AccessPackage)
    /// One incoming request in full, then the decision on it, over To review.
    case reviewRequest(ApprovalKey)
    /// Ending roles a run of this profile activated, over the profile's run form.
    case deactivateProfile(UUID)
    /// The roles a manual-roles tenant is believed to hold, over the tenant's roles.
    case knownRoles(TenantKey)
    /// The profile library, a profile's editor, or a new profile, over the view they were opened from.
    case profiles(ProfilesPage)
    case settings
}

extension PanelContent {
    /// The views with the filter field and the select-roles toggle: everything but a profile and the access packages.
    var isRoleView: Bool {
        switch self {
        case .home, .roleList, .tenant: true
        case .profile, .accessPackages, .requestPackage, .settings, .reviewSelection, .reviewRequest, .deactivateProfile, .knownRoles, .profiles: false
        }
    }
}

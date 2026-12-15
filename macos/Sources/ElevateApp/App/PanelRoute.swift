import Foundation
import ElevateCore

enum PanelRoute: Codable, Hashable {
    case activate([RoleKey])
    case configureRoles(TenantKey)
    case addTenant(String)        // identity id
    case discoverTenants(String)  // identity id
    case changeRegistration(String)  // identity id
    case addAccount
    case saveProfile([RoleKey])
    case runProfile(UUID)
    case deactivateProfile(UUID)
    case manageProfiles
    case review(ApprovalKey)
}

/// A scheduled "access package expired" notification: the assignment id keys it, so repeated
/// polls replace rather than duplicate.
struct PackageExpiry: Hashable, Sendable {
    let id: String
    let packageName: String
    let tenantName: String
    let at: Date
}

protocol ExpiryNotifying: Sendable {
    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async
    /// Posts a notification immediately; used to report the outcome of a quick activation.
    func notify(title: String, body: String) async
    /// Posts a notification whose click opens To review at this request.
    func notifyApproval(title: String, body: String, request: ApprovalKey) async
    /// Replaces the set of access package expiries to notify about at their end dates.
    func setPackageExpiries(_ expiries: [PackageExpiry]) async
    /// Private previews: generic text and no quick actions in every alert posted from now on.
    func setHidesDetails(_ hide: Bool)
    /// Whether the system refuses Elevate's notifications.
    func isDenied() async -> Bool
}

extension ExpiryNotifying {
    func setHidesDetails(_ hide: Bool) {}
    func isDenied() async -> Bool { false }
    func notifyApproval(title: String, body: String, request: ApprovalKey) async { await notify(title: title, body: body) }
}

struct NoopNotifier: ExpiryNotifying {
    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async {}
    func notify(title: String, body: String) async {}
    func setPackageExpiries(_ expiries: [PackageExpiry]) async {}
}

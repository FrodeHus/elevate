import Foundation

/// Whether a sign-in can do something in a tenant. `unknown` is its own answer: no evidence is
/// never recorded as a refusal.
public enum Capability: Sendable, Equatable {
    case available, unavailable, unknown
}

/// What an account's sign-in can do with Microsoft Graph in one tenant, judged only from the
/// scopes the token service reported alongside the token. The access token itself is never read.
/// A capability says the app holds a permission; the service still decides each request.
public struct SignInCapabilities: Sendable, Equatable {
    public let entraRead: Capability
    public let entraActivation: Capability
    public let groups: Capability
    public let accessPackages: Capability

    public static let unknown = SignInCapabilities(granted: nil)

    /// Scopes any one of which lets the caller list its eligible Entra directory roles.
    public static let entraReadScopes: Set<String> = [
        "RoleEligibilitySchedule.Read.Directory", "RoleEligibilitySchedule.ReadWrite.Directory",
        "RoleManagement.Read.Directory", "RoleManagement.Read.All", "RoleManagement.ReadWrite.Directory",
    ]
    /// Scopes any one of which lets the caller self-activate Entra directory roles.
    public static let entraActivationScopes: Set<String> = [
        "RoleAssignmentSchedule.ReadWrite.Directory", "RoleManagement.ReadWrite.Directory", "PrivilegedAccess.ReadWrite.AzureAD",
    ]
    /// Scopes any one of which lets the caller list its eligible PIM for Groups memberships.
    public static let groupScopes: Set<String> = [
        "PrivilegedEligibilitySchedule.Read.AzureADGroup", "PrivilegedEligibilitySchedule.ReadWrite.AzureADGroup",
        "PrivilegedAccess.Read.AzureADGroup", "PrivilegedAccess.ReadWrite.AzureADGroup",
    ]
    public static let accessPackageScopes: Set<String> = [EntitlementScopes.claim]

    /// - Parameter granted: scope names as the token service reported them, or nil when it reported none.
    public init(granted: Set<String>?) {
        // An empty report is no evidence either: every issued token carries at least one scope.
        let names = granted.map(Self.normalized).flatMap { $0.isEmpty ? nil : $0 }
        func judge(_ wanted: Set<String>) -> Capability {
            guard let names else { return .unknown }
            return names.isDisjoint(with: Self.normalized(wanted)) ? .unavailable : .available
        }
        entraRead = judge(Self.entraReadScopes)
        entraActivation = judge(Self.entraActivationScopes)
        groups = judge(Self.groupScopes)
        accessPackages = judge(Self.accessPackageScopes)
    }

    /// Splits a token response's space-separated `scope` value. nil stays nil.
    public static func scopes(reported: String?) -> Set<String>? {
        reported.map { Set($0.split(separator: " ").map(String.init)) }
    }

    /// The service reports a scope bare ("User.Read") or resource-qualified
    /// ("https://graph.microsoft.com/User.Read"), in either case: compare bare and lowercased.
    static func normalized(_ scopes: Set<String>) -> Set<String> {
        Set(scopes.map { ($0.split(separator: "/").last.map(String.init) ?? $0).lowercased() })
    }
}

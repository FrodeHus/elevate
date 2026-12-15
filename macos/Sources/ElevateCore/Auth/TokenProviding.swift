import Foundation

public enum GraphScopes {
    public static let userRead = "https://graph.microsoft.com/User.Read"
    public static let all = [
        "https://graph.microsoft.com/User.Read",
        "https://graph.microsoft.com/RoleEligibilitySchedule.Read.Directory",
        "https://graph.microsoft.com/RoleAssignmentSchedule.ReadWrite.Directory",
        "https://graph.microsoft.com/RoleManagementPolicy.Read.Directory",
    ]
}

public enum ArmScopes {
    public static let all = ["https://management.azure.com/user_impersonation"]
}

/// Delegated Graph permissions for PIM for Groups. Admin-consent only, like the Entra PIM scopes.
public enum GroupScopes {
    public static let all = [
        "https://graph.microsoft.com/PrivilegedEligibilitySchedule.Read.AzureADGroup",
        "https://graph.microsoft.com/PrivilegedAssignmentSchedule.ReadWrite.AzureADGroup",
        "https://graph.microsoft.com/RoleManagementPolicy.Read.AzureADGroup",
    ]
}

/// PIM for app roles (preview).
public enum AppRoleScopes {
    // shortcut: the preview accepts the PIM for Groups scopes, which every tenant has already consented
    // to. Switch to the three *.EntraAppRole scopes (and add them to the registration and the consent
    // URL) if Graph starts refusing these.
    public static let all = GroupScopes.all
}

/// Delegated Graph permission for self-service entitlement management (access packages).
/// User-consentable: no admin consent is needed, unlike the PIM scopes above.
public enum EntitlementScopes {
    public static let all = ["https://graph.microsoft.com/EntitlementMgmt-SubjectAccess.ReadWrite"]
    /// The bare scope name as it appears in a token's `scp` claim.
    public static let claim = "EntitlementMgmt-SubjectAccess.ReadWrite"
}

public protocol TokenProviding: Sendable {
    /// Interactive sign-in against the `organizations` authority using the given method. Returns the new identity.
    func signIn(method: SignInMethod) async throws -> Identity
    func signOut(_ identity: Identity) async throws
    func identities() async throws -> [Identity]
    /// Silent acquisition for `tenantId`. Throws `PIMError.interactionRequired` when a prompt is needed.
    func accessToken(identity: Identity, tenantId: String, scopes: [String]) async throws -> String
    /// Silent acquisition that may bypass the cache. A propagation probe needs a token minted after
    /// the activation, because the claims it reads — a directory role, a group membership — are
    /// fixed when the token is issued; every other caller wants the cached one.
    func accessToken(identity: Identity, tenantId: String, scopes: [String], forceRefresh: Bool) async throws -> String
    /// Whether `accessToken(identity:tenantId:scopes:forceRefresh:)` honours a forced refresh.
    var canForceRefresh: Bool { get }
    /// Interactive acquisition, optionally carrying a claims challenge. Throws `PIMError.consentRequired` on AADSTS65001.
    @discardableResult
    func acquireInteractively(identity: Identity, tenantId: String, scopes: [String], claims: String?) async throws -> String
    /// The scope names the token service reported with the token last issued to `identity` for
    /// these scopes' resource in `tenantId`. nil when it reported none, or no token has been
    /// issued since launch. Evidence for `SignInCapabilities`; never read out of the token.
    func grantedScopes(identity: Identity, tenantId: String, scopes: [String]) async -> Set<String>?
}

public extension TokenProviding {
    /// The default returns the cached token, so a provider that cannot force a refresh (a test
    /// double, a provider over a pre-issued token) keeps working; the probe then reports that it
    /// cannot tell rather than reporting a stale answer as fact.
    func accessToken(identity: Identity, tenantId: String, scopes: [String], forceRefresh: Bool) async throws -> String {
        try await accessToken(identity: identity, tenantId: tenantId, scopes: scopes)
    }

    var canForceRefresh: Bool { false }

    /// A provider that keeps no record of what the service reported has no evidence to give.
    func grantedScopes(identity: Identity, tenantId: String, scopes: [String]) async -> Set<String>? { nil }
}

public enum InteractionRetry {
    /// Runs `operation`; on `interactionRequired` or `claimsChallenge` acquires a token interactively once and retries once.
    /// `fallbackClaims` is sent when the service demanded interaction without saying which claims
    /// it wants (a PIM MFA rule), so the browser actually re-verifies instead of silently reusing the session.
    public static func run<T: Sendable>(
        tokens: any TokenProviding, identity: Identity, tenantId: String, scopes: [String],
        fallbackClaims: String? = nil, operation: () async throws -> T
    ) async throws -> T {
        do {
            return try await operation()
        } catch PIMError.interactionRequired {
            try await tokens.acquireInteractively(identity: identity, tenantId: tenantId, scopes: scopes, claims: fallbackClaims)
            return try await operation()
        } catch PIMError.claimsChallenge(let claims) {
            try await tokens.acquireInteractively(identity: identity, tenantId: tenantId, scopes: scopes, claims: claims)
            return try await operation()
        }
    }
}

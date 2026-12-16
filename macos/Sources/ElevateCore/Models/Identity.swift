import Foundation

/// A signed-in Entra user. `id` is MSAL's home account identifier.
public struct Identity: Codable, Hashable, Sendable, Identifiable {
    public let id: String
    public var upn: String
    public var displayName: String
    public var homeTenantId: String
    public var signInMethod: SignInMethod
    /// Set on an account imported from a configuration file until the same account signs in here.
    /// Nil, and absent from `state.json`, for an account that has signed in.
    public var state: AccountState?

    /// An imported account no one has signed in to here yet. It never signs in, refreshes,
    /// activates or looks up a token by itself.
    public enum AccountState: String, Codable, Hashable, Sendable {
        /// Its sign-in method is known: Sign in.
        case disconnected
        /// Its registration was left for later: Set up chooses one, then signs in.
        case setupRequired
    }

    public init(id: String, upn: String, displayName: String, homeTenantId: String, signInMethod: SignInMethod = .ownApp,
                state: AccountState? = nil) {
        self.id = id
        self.upn = upn
        self.displayName = displayName
        self.homeTenantId = homeTenantId
        self.signInMethod = signInMethod
        self.state = state
    }

    enum CodingKeys: String, CodingKey { case id, upn, displayName, homeTenantId, signInMethod, state }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(String.self, forKey: .id)
        upn = try c.decode(String.self, forKey: .upn)
        displayName = try c.decode(String.self, forKey: .displayName)
        homeTenantId = try c.decode(String.self, forKey: .homeTenantId)
        signInMethod = try c.decodeIfPresent(SignInMethod.self, forKey: .signInMethod) ?? .ownApp
        state = try c.decodeIfPresent(AccountState.self, forKey: .state)
    }

    public var isConnected: Bool { state == nil }
}

public struct TenantKey: Codable, Hashable, Sendable {
    public let identityId: String
    public let tenantId: String
    public init(identityId: String, tenantId: String) {
        self.identityId = identityId
        self.tenantId = tenantId
    }
}

/// One tenant an identity can act in. The same identity may have many.
public struct TenantContext: Codable, Hashable, Sendable, Identifiable {
    public enum Source: String, Codable, Sendable { case home, discovered, manual }
    public enum DiscoveryMode: String, Codable, Sendable { case automatic, manualRoles }

    public var identityId: String
    public var tenantId: String
    public var displayName: String
    public var source: Source
    public var discoveryMode: DiscoveryMode
    /// Object id of the identity *inside this tenant* (guests differ per tenant).
    public var principalObjectId: String?
    public var lastDiscoveryError: String?
    /// Set when Azure resource reads are pointless in this tenant (no ARM access, sign-in not completed).
    /// While it is set the Azure provider is skipped entirely; "Retry discovery" clears it.
    public var azureUnavailableReason: String?
    /// What the Graph token in this tenant allows for Entra roles. nil until a refresh has looked
    /// at a token; the UI then falls back to the sign-in method's known capabilities.
    public var entraActivation: EntraActivationSupport?
    /// Set when the group PIM reads are not permitted in this tenant (missing admin consent).
    /// The group provider is skipped while it is set; "Retry discovery" clears it.
    public var groupsUnavailableReason: String?
    /// Whether the Graph token in this tenant carries the entitlement management scope, so the
    /// access packages entry point is shown. nil until a refresh has looked at a token.
    public var accessPackagesAvailable: Bool?
    /// The square logo from the tenant's company branding, shown in place of its monogram. nil
    /// when the tenant has none (Microsoft's default) or it has not been read yet.
    public var logoURL: URL?
    /// The same logo drawn for a dark background, used in dark mode.
    public var darkLogoURL: URL?

    public var id: TenantKey { TenantKey(identityId: identityId, tenantId: tenantId) }

    public init(identityId: String, tenantId: String, displayName: String, source: Source,
                discoveryMode: DiscoveryMode = .automatic, principalObjectId: String? = nil,
                lastDiscoveryError: String? = nil, azureUnavailableReason: String? = nil,
                entraActivation: EntraActivationSupport? = nil, groupsUnavailableReason: String? = nil,
                accessPackagesAvailable: Bool? = nil, logoURL: URL? = nil, darkLogoURL: URL? = nil) {
        self.identityId = identityId
        self.tenantId = tenantId
        self.displayName = displayName
        self.source = source
        self.discoveryMode = discoveryMode
        self.principalObjectId = principalObjectId
        self.lastDiscoveryError = lastDiscoveryError
        self.azureUnavailableReason = azureUnavailableReason
        self.entraActivation = entraActivation
        self.groupsUnavailableReason = groupsUnavailableReason
        self.accessPackagesAvailable = accessPackagesAvailable
        self.logoURL = logoURL
        self.darkLogoURL = darkLogoURL
    }
}

/// Whether the signed-in account may activate Entra directory roles in a tenant, as proven by
/// the scopes Microsoft actually put in its Graph token (or by a refused activation).
public enum EntraActivationSupport: Codable, Hashable, Sendable {
    case supported
    case unsupported(reason: String)

    public var reason: String? {
        if case .unsupported(let r) = self { return r }
        return nil
    }
}

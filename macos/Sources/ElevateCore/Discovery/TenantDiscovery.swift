import Foundation

public struct DiscoveredTenant: Hashable, Sendable, Identifiable {
    public let tenantId: String
    public let displayName: String
    public let defaultDomain: String?
    public var id: String { tenantId }

    public init(tenantId: String, displayName: String, defaultDomain: String?) {
        self.tenantId = tenantId
        self.displayName = displayName
        self.defaultDomain = defaultDomain
    }
}

public struct TenantDiscovery: Sendable {
    let http: any HTTPClient
    let tokens: any TokenProviding

    public init(http: any HTTPClient, tokens: any TokenProviding) {
        self.http = http
        self.tokens = tokens
    }

    struct ArmTenant: Decodable { let tenantId: String; let displayName: String?; let defaultDomain: String? }
    struct ArmCollection: Decodable { let value: [ArmTenant] }

    /// Every tenant the identity can reach, via Azure Resource Manager using a home-tenant token.
    public func discoverTenants(identity: Identity) async throws -> [DiscoveredTenant] {
        let transport = GraphTransport(http: http, tokens: tokens)
        let url = URL(string: "https://management.azure.com/tenants?api-version=2022-12-01")!
        let r = try await transport.get(identity: identity, tenantId: identity.homeTenantId, url: url, scopes: ArmScopes.all)
        return try JSONDecoder().decode(ArmCollection.self, from: r.body).value.map {
            DiscoveredTenant(tenantId: $0.tenantId, displayName: $0.displayName ?? $0.defaultDomain ?? $0.tenantId, defaultDomain: $0.defaultDomain)
        }
    }

    /// Accepts a tenant GUID or a verified domain; domains are resolved via the OpenID configuration issuer.
    public func resolveTenantId(domainOrId: String) async throws -> String {
        try await Self.tenantId(domainOrId: domainOrId, http: http)
    }

    /// The lookup behind `resolveTenantId`, without the token provider an instance needs: a GUID
    /// passes straight through, a domain costs one unauthenticated request. Shared with
    /// `ManagedTenantResolver`.
    static func tenantId(domainOrId: String, http: any HTTPClient) async throws -> String {
        let input = domainOrId.trimmingCharacters(in: .whitespacesAndNewlines)
        if input.wholeMatch(of: /[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}/) != nil {
            return input.lowercased()
        }
        guard let escaped = input.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed),
              let url = URL(string: "https://login.microsoftonline.com/\(escaped)/v2.0/.well-known/openid-configuration") else {
            throw PIMError.unexpected(status: 0, body: "Invalid tenant '\(input)'")
        }
        let r = try await http.send(HTTPRequest(method: "GET", url: url))
        guard r.status == 200 else { throw PIMError.unexpected(status: r.status, body: "Unknown tenant '\(input)'") }
        struct Config: Decodable { let issuer: String }
        let issuer = try JSONDecoder().decode(Config.self, from: r.body).issuer
        guard let m = issuer.firstMatch(of: /([0-9a-fA-F-]{36})/) else {
            throw PIMError.unexpected(status: 200, body: "No tenant id in issuer \(issuer)")
        }
        return String(m.1).lowercased()
    }

    /// Display name from Graph `/organization` inside that tenant.
    public func tenantDisplayName(identity: Identity, tenantId: String) async throws -> String {
        let transport = GraphTransport(http: http, tokens: tokens)
        let url = URL(string: GraphTransport.graphBase.absoluteString + "/organization?$select=id,displayName")!
        let r = try await transport.get(identity: identity, tenantId: tenantId, url: url, scopes: [GraphScopes.userRead])
        struct Org: Decodable { let displayName: String? }
        struct Col: Decodable { let value: [Org] }
        return try JSONDecoder().decode(Col.self, from: r.body).value.first?.displayName ?? tenantId
    }

    /// The square logos of the tenant's company branding, from its public sign-in page: no token and
    /// no admin role needed, unlike Graph's branding API. `light` is drawn for the white sign-in page,
    /// `dark` for a dark background; either is nil when the tenant has not set it.
    /// Throws when the page could not be read, so a caller keeps the logos it already has.
    public func tenantLogos(tenantId: String) async throws -> (light: URL?, dark: URL?) {
        // The Azure CLI's public client exists in every tenant, so the page renders for any of them.
        guard let url = URL(string: "https://login.microsoftonline.com/\(tenantId)/oauth2/v2.0/authorize?client_id=04b07795-8ddb-461a-bbee-02f9e1bf7b46&response_type=code&scope=openid&redirect_uri=http%3A%2F%2Flocalhost") else { return (nil, nil) }
        let r = try await http.send(HTTPRequest(method: "GET", url: url))
        guard r.status == 200 else { throw PIMError.unexpected(status: r.status, body: "Sign-in page of \(tenantId)") }
        let page = String(decoding: r.body, as: UTF8.self)
        return (Self.brandingURL("TileLogo", in: page), Self.brandingURL("TileDarkLogo", in: page))
    }

    /// shortcut: reads ESTS's embedded page config, which is not a documented API; if Microsoft
    /// renames it the tenant just keeps its monogram. Upgrade to Graph branding if that changes.
    static func brandingURL(_ key: String, in page: String) -> URL? {
        guard let pattern = try? Regex(#""staticTenantBranding":\[\{[^\]]*?""# + key + #"":"(https:[^"]+)""#),
              let m = page.firstMatch(of: pattern), let value = m.output[1].substring else { return nil }
        return URL(string: String(value).replacingOccurrences(of: "\\u0026", with: "&"))
    }
}

import Testing
import Foundation
@testable import ElevateCore

@Suite struct TenantDiscoveryTests {
    let identity = Identity(id: "id1", upn: "u@contoso.com", displayName: "U", homeTenantId: "t-home")

    @Test func listsTenantsFromARM() async throws {
        let http = StubHTTPClient()
        let tokens = FakeTokenProvider()
        await http.on("GET", "management.azure.com/tenants", body: Fixtures.data("arm-tenants"))
        let d = TenantDiscovery(http: http, tokens: tokens)
        let tenants = try await d.discoverTenants(identity: identity)
        #expect(tenants.map(\.tenantId) == ["t-home", "t-cust", "t-nodisplay"])
        #expect(tenants[1].displayName == "Fabrikam")
        #expect(tenants[2].displayName == "t-nodisplay")
        let req = await http.requests.first!
        #expect(req.headers["Authorization"] == "Bearer token-t-home")
        #expect(req.url.absoluteString.contains("api-version=2022-12-01"))
        #expect(await tokens.silentCalls == ["t-home"])
    }

    @Test func resolvesDomainThroughOpenIdConfiguration() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "fabrikam.com/v2.0/.well-known/openid-configuration",
                      body: Data(#"{"issuer":"https://login.microsoftonline.com/11111111-2222-3333-4444-555555555555/v2.0"}"#.utf8))
        let d = TenantDiscovery(http: http, tokens: FakeTokenProvider())
        #expect(try await d.resolveTenantId(domainOrId: "fabrikam.com") == "11111111-2222-3333-4444-555555555555")
    }

    @Test func passesGuidThroughWithoutNetwork() async throws {
        let http = StubHTTPClient()
        let d = TenantDiscovery(http: http, tokens: FakeTokenProvider())
        #expect(try await d.resolveTenantId(domainOrId: " 11111111-2222-3333-4444-555555555555 ") == "11111111-2222-3333-4444-555555555555")
        #expect(await http.requests.isEmpty)
    }

    @Test func unknownDomainThrows() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "openid-configuration", status: 400, body: Data(#"{"error":"invalid_tenant"}"#.utf8))
        let d = TenantDiscovery(http: http, tokens: FakeTokenProvider())
        await #expect(throws: PIMError.self) { _ = try await d.resolveTenantId(domainOrId: "nope.example") }
    }

    @Test func readsOrganizationDisplayName() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "/organization", body: Data(#"{"value":[{"id":"t-cust","displayName":"Fabrikam AS"}]}"#.utf8))
        let d = TenantDiscovery(http: http, tokens: FakeTokenProvider())
        #expect(try await d.tenantDisplayName(identity: identity, tenantId: "t-cust") == "Fabrikam AS")
    }

    @Test func readsTileLogoFromSignInPage() async throws {
        let http = StubHTTPClient()
        await http.on("GET", "t-cust/oauth2/v2.0/authorize", body: Data(#"var $Config={"staticTenantBranding":[{"Locale":0,"BannerLogo":"https://cdn/b","TileLogo":"https://cdn/t/tilelogo?ts=1\u0026x=2","TileDarkLogo":"https://cdn/t/tiledarklogo","LayoutTemplateConfig":{"a":1}}],"urlDefaultFavicon":"https://cdn/f.ico"};"#.utf8))
        let d = TenantDiscovery(http: http, tokens: FakeTokenProvider())
        let logos = try await d.tenantLogos(tenantId: "t-cust")
        #expect(logos.light?.absoluteString == "https://cdn/t/tilelogo?ts=1&x=2")
        #expect(logos.dark?.absoluteString == "https://cdn/t/tiledarklogo")
    }

    @Test func noTileLogoMeansMonogram() {
        #expect(TenantDiscovery.brandingURL("TileLogo", in: #"{"staticTenantBranding":null,"urlDefaultFavicon":"https://cdn/f.ico"}"#) == nil)
        #expect(TenantDiscovery.brandingURL("TileLogo", in: #"{"staticTenantBranding":[{"Locale":0,"TileLogo":"","BackgroundColor":"white"}]}"#) == nil)
    }
}

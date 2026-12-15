import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// An Azure CLI / PowerShell account reads Graph PIM only where the token service reported a
/// scope for it, and a missing report is "unknown", never a stored refusal.
@MainActor
struct AppModelSignInCapabilitiesTests {
    private static let pimScopes: Set<String> = [
        "https://graph.microsoft.com/RoleEligibilitySchedule.Read.Directory",
        "https://graph.microsoft.com/PrivilegedEligibilitySchedule.Read.AzureADGroup",
    ]

    /// Set after bootstrap: a first-party identity with no Keychain refresh token is signed out during it.
    private func model(_ method: SignInMethod, http: StubHTTPClient, tokens: FakeTokenProvider) async -> AppModel {
        let model = await makeModel(http: http, online: true, tokens: tokens)
        model.state.identities = [Sample.identity(method: method)]
        model.state.tenants = [Sample.tenant()]
        return model
    }

    @Test func withoutEvidenceAnAzureCLIAccountAsksGraphForNoRoles() async {
        let http = StubHTTPClient()
        let model = await model(.azureCLI, http: http, tokens: FakeTokenProvider())
        defer { cleanup(model) }
        await model.refreshAll()
        #expect(await http.requests(matching: "roleManagement/directory").isEmpty)
        #expect(await http.requests(matching: "privilegedAccess").isEmpty)
        #expect(model.signInCapabilities[Sample.tenantKey] == .unknown)
        #expect(model.groupsUnavailableReason(for: Sample.tenantKey) != nil)
    }

    @Test func reportedScopesOpenTheMatchingReadsOnly() async {
        let http = StubHTTPClient()
        let tokens = FakeTokenProvider()
        await tokens.setReportedScopes(["https://graph.microsoft.com/RoleEligibilitySchedule.Read.Directory"], tenantId: Sample.tenantId)
        let model = await model(.azureCLI, http: http, tokens: tokens)
        defer { cleanup(model) }
        await model.refreshAll()
        #expect(await !http.requests(matching: "roleEligibilitySchedules").isEmpty)
        #expect(await http.requests(matching: "privilegedAccess").isEmpty)
        // A read scope shows nothing about activation: the rows stay view-only.
        #expect(model.canActivate(Sample.entraKey) == false)
    }

    @Test func aRefreshWithoutEvidenceKeepsTheLastAnswerUntilDiscoveryIsReset() async {
        let http = StubHTTPClient()
        let tokens = FakeTokenProvider()
        await tokens.setReportedScopes(Self.pimScopes, tenantId: Sample.tenantId)
        let model = await model(.azurePowerShell, http: http, tokens: tokens)
        defer { cleanup(model) }
        await model.refreshAll()
        #expect(model.groupsUnavailableReason(for: Sample.tenantKey) == nil)
        let before = await http.requests(matching: "privilegedAccess/group").count
        #expect(before > 0)

        await tokens.setReportedScopes(nil, tenantId: Sample.tenantId)
        await model.refreshAll()
        #expect(await http.requests(matching: "privilegedAccess/group").count > before)

        model.resetDiscoveryFlags(Sample.tenantKey)
        #expect(model.signInCapabilities[Sample.tenantKey] == nil)
        #expect(model.groupsUnavailableReason(for: Sample.tenantKey) != nil)
    }

    @Test func aRefusedActivationIsStoredAsUnsupportedOnlyWhenTheWriteScopeIsKnownMissing() async {
        for (reported, stored) in [(nil, false), (["User.Read", "RoleEligibilitySchedule.Read.Directory"], true)] as [(Set<String>?, Bool)] {
            let http = StubHTTPClient()
            await http.on("GET", "/me?", body: Data(#"{"id":"user-obj-1"}"#.utf8))
            await http.on("POST", "roleAssignmentScheduleRequests", status: 403,
                          body: Data(#"{"error":{"code":"Forbidden","message":"Refused by policy."}}"#.utf8))
            let tokens = FakeTokenProvider()
            await tokens.setReportedScopes(reported, tenantId: Sample.tenantId)
            let model = await model(.custom(clientId: "11111111-1111-1111-1111-111111111111"), http: http, tokens: tokens)
            _ = await model.activate([ActivationRequest(roleKey: Sample.entraKey, duration: .seconds(3600), justification: "j")])
            #expect((model.tenant(Sample.tenantKey)?.entraActivation != nil) == stored)
            cleanup(model)
        }
    }
}

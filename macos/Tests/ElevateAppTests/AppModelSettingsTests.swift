import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelSettingsTests {
    private static let savedId = "11111111-2222-3333-4444-555555555555"
    private static let newId = "22222222-2222-3333-4444-555555555555"
    private static let armTenants = Data(#"""
    {"value":[{"tenantId":"tenant-1","displayName":"Contoso","defaultDomain":"contoso.com"},
              {"tenantId":"t-north","displayName":"North Lab","defaultDomain":"north.example"}]}
    """#.utf8)

    private func twoAccounts() -> AppState {
        var state = AppState()
        state.identities = [Sample.identity("id-1"), Sample.identity("id-2")]
        state.tenants = [Sample.tenant(), Sample.tenant(identityId: "id-2", tenantId: "tenant-2", name: "Fabrikam")]
        return state
    }

    @Test func pastedClientIdKeepsTheOneGuid() {
        let id = "11111111-2222-3333-4444-555555555555"
        #expect(AppSettings.pastedClientId("\n:\n\(id)") == id)
        #expect(AppSettings.pastedClientId("Application (client) ID : \(id) ") == id)
        // A GUID alone, a partial one, or two of them are left as typed.
        #expect(AppSettings.pastedClientId(" \(id) ") == " \(id) ")
        #expect(AppSettings.pastedClientId("11111111-2222") == "11111111-2222")
        #expect(AppSettings.pastedClientId("\(id) \(id)") == "\(id) \(id)")
    }

    @Test func settingsLeavesTheViewUnderneathAlone() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        model.select(.tenant(Sample.tenantKey))
        model.searchQuery = "reader"
        model.selectMode = true

        model.openSettings(.accounts)
        #expect(model.panelContent == .settings)
        #expect(model.rolesContent == .tenant(Sample.tenantKey))
        // Escape has nothing transient to dismiss here, and must not eat the hidden search.
        #expect(!model.handleEscape())
        model.accountPage = .discover("id-1")
        #expect(model.handleEscape())
        #expect(model.accountPage == nil)
        #expect(model.panelContent == .settings)

        model.closeSettings()
        #expect(model.panelContent == .tenant(Sample.tenantKey))
        #expect(model.searchQuery == "reader")
        #expect(model.selectMode)
    }

    @Test func accountPageFromOutsideSettingsBacksOutToTheCaller() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        model.select(.tenant(Sample.tenantKey))

        // Identity menu or "No roles" card: one Back step returns to the tenant.
        model.openAccountPage(.discover("id-2"))
        #expect(model.panelContent == .settings)
        #expect(model.settingsSection == .accounts)
        #expect(model.accountPage == .discover("id-2"))
        #expect(model.handleEscape())
        #expect(model.panelContent == .tenant(Sample.tenantKey))
        #expect(model.accountPage == nil)

        // From within Settings, Back returns to the account list.
        model.openSettings(.general)
        model.openAccountPage(.addTenant("id-1"))
        #expect(model.settingsTitle == "Add tenant")
        model.closeAccountPage()
        #expect(model.panelContent == .settings)
        #expect(model.settingsSection == .accounts)
        #expect(model.accountPage == nil)
    }

    @Test func sharedAppDisclosureIsOneBackStepInsideSettings() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        model.openSettings(.registration)
        model.reviewingSharedApp = true
        #expect(model.settingsTitle == SharedAppConsent.title)
        #expect(model.handleEscape())
        #expect(!model.reviewingSharedApp)
        #expect(model.panelContent == .settings)
        #expect(model.settingsTitle == "App registration")

        // Leaving Settings never brings the page back on the next visit.
        model.reviewingSharedApp = true
        model.closeSettings()
        model.openSettings(.registration)
        #expect(!model.reviewingSharedApp)
    }

    @Test func organizationIsListedOnlyUnderPolicy() async {
        let plain = await makeModel()
        defer { cleanup(plain) }
        #expect(!plain.settingsSections.contains(.organization))
        let managed = await makeModel(managed: .load(from: DictionaryManagedSource(["MinimumJustificationLength": 12])))
        defer { cleanup(managed) }
        #expect(managed.settingsSections.contains(.organization))
    }

    @Test func accountSearchKeepsTheParentAccountWithEachMatch() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        #expect(model.settingsAccounts(matching: "").map(\.identity.id) == ["id-1", "id-2"])
        let byTenant = model.settingsAccounts(matching: " fabri ")
        #expect(byTenant.map(\.identity.id) == ["id-2"])
        #expect(byTenant.first?.tenants.map(\.displayName) == ["Fabrikam"])
        #expect(model.settingsAccounts(matching: "TENANT-1").map(\.identity.id) == ["id-1"])
        #expect(model.settingsAccounts(matching: "id-2@example").first?.tenants.count == 1)
        #expect(model.settingsAccounts(matching: "nothing").isEmpty)
    }

    @Test func defaultRegistrationChangeTouchesOnlyAccountsThatFollowIt() async throws {
        let settings = makeSettings()
        settings.clientId = Self.savedId
        let model = await makeModel(settings: settings, ownAppViaLoopback: true)
        defer { cleanup(model) }
        var state = AppState()
        state.identities = [Sample.identity("own"), Sample.identity("pin", method: .pinned(Self.newId)),
                            Sample.identity("cli", method: .azureCLI)]
        for id in ["own", "pin", "cli"] { state.upsertTenant(Sample.tenant(identityId: id)) }
        // Set after bootstrap, which would flag every account for having no saved token.
        model.state = state
        model.signInNeeded = []
        #expect(model.defaultRegistrationAccounts.map(\.id) == ["own"])

        // Unchanged, malformed, or reviewed against a list that no longer holds: nothing is stored.
        #expect(throws: PIMError.self) { try model.changeDefaultRegistration(to: Self.savedId.uppercased(), reviewed: ["own"]) }
        #expect(throws: PIMError.self) { try model.changeDefaultRegistration(to: "not-a-guid", reviewed: ["own"]) }
        #expect(try !model.changeDefaultRegistration(to: Self.newId, reviewed: []))
        #expect(model.settings.clientId == Self.savedId)
        #expect(model.signInNeeded.isEmpty)

        #expect(try model.changeDefaultRegistration(to: " \(Self.newId) ", reviewed: ["own"]))
        #expect(model.settings.clientId == Self.newId)
        #expect(model.signInNeeded == ["own"])
        #expect(model.tenants(for: "own").count == 1)
    }

    @Test func defaultRegistrationWaitsForRequestsOfAnyAccount() async throws {
        let settings = makeSettings()
        settings.clientId = Self.savedId
        let model = await makeModel(settings: settings, ownAppViaLoopback: true)
        defer { cleanup(model) }
        var state = AppState()
        state.identities = [Sample.identity("own"), Sample.identity("pin", method: .pinned(Self.newId))]
        for id in ["own", "pin"] { state.upsertTenant(Sample.tenant(identityId: id)) }
        model.state = state
        model.signInNeeded = []
        // An account the change does not sign out still loses its running request to the reset.
        let pinned = RoleKey(identityId: "pin", tenantId: "tenant-pin", scope: .entraDirectory(roleDefinitionId: "r", directoryScopeId: "/"))
        func refused() -> Bool {
            do { _ = try model.changeDefaultRegistration(to: Self.newId, reviewed: ["own"]); return false }
            catch { return (error as? PIMError)?.userMessage == AppModel.requestInFlightNotice }
        }
        model.inFlight = [pinned]
        #expect(refused())
        model.inFlight = []
        model.decisionInFlight = [ApprovalKey(tenantKey: pinned.tenantKey, kind: .entraDirectory, requestId: "req")]
        #expect(refused())
        model.decisionInFlight = []
        model.signInsInFlight = 1
        #expect(refused())
        #expect(model.settings.clientId == Self.savedId)
        #expect(model.inFlight.isEmpty && model.signInNeeded.isEmpty)
        model.signInsInFlight = 0
        #expect(try model.changeDefaultRegistration(to: Self.newId, reviewed: ["own"]))
    }

    @Test func managedDefaultRegistrationCannotBeChanged() async {
        let managed = ManagedConfiguration.load(from: DictionaryManagedSource(["ClientId": Self.savedId]))
        let model = await makeModel(managed: managed)
        defer { cleanup(model) }
        #expect(throws: PIMError.self) { try model.changeDefaultRegistration(to: Self.newId, reviewed: []) }
        #expect(model.settings.clientId == Self.savedId)
    }

    @Test func trackingRechecksMembershipAndFailsEachTenantOnItsOwn() async {
        let http = StubHTTPClient()
        await http.on("GET", "management.azure.com/tenants", body: Self.armTenants)
        let model = await makeModel(state: twoAccounts(), http: http, online: true)
        defer { cleanup(model) }
        model.signInNeeded = []

        let failures = await model.trackDiscovered(identityId: "id-1", tenantIds: ["t-north", "t-gone"])
        #expect(Array(failures.keys) == ["t-gone"])
        // Only the chosen account gains the tenant.
        #expect(model.tenants(for: "id-1").map(\.tenantId).sorted() == ["t-north", "tenant-1"])
        #expect(model.tenants(for: "id-2").map(\.tenantId) == ["tenant-2"])
        // Retrying what failed leaves the tenant that went through as it is.
        #expect(await model.trackDiscovered(identityId: "id-1", tenantIds: ["t-gone"]).keys.sorted() == ["t-gone"])
        #expect(model.tenants(for: "id-1").count == 2)
    }

    @Test func trackingOfflineFailsEveryTenantAndTracksNothing() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        let failures = await model.trackDiscovered(identityId: "id-1", tenantIds: ["t-north"])
        #expect(failures == ["t-north": AppModel.offlineDiscoveryMessage])
        #expect(model.tenants(for: "id-1").count == 1)
    }

    @Test func addingATenantTheAccountAlreadyTracksIsRefused() async {
        let model = await makeModel(state: twoAccounts(), online: true)
        defer { cleanup(model) }
        await #expect(throws: PIMError.self) {
            try await model.addTenant(identityId: "id-1", domainOrId: "aaaaaaaa-0000-0000-0000-000000000001")
            try await model.addTenant(identityId: "id-1", domainOrId: "AAAAAAAA-0000-0000-0000-000000000001")
        }
        #expect(model.tenants(for: "id-1").count == 2)
    }

    @Test func removalNamesWhatElevateHoldsLocally() async {
        let model = await makeModel(state: twoAccounts())
        defer { cleanup(model) }
        #expect(model.localEntries { $0 == Sample.tenantKey } == nil)
        model.state.profiles = [ActivationProfile(name: "P", entries: [.init(roleKey: Sample.entraKey)])]
        #expect(model.localEntries { $0 == Sample.tenantKey } == "1 profile entry")
        #expect(model.localEntries { $0.identityId == "id-2" } == nil)
    }
}

import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Which Add account screen each configuration resolves to, from the live model.
@MainActor
struct AppModelAddAccountRoutesTests {
    static let id = "11111111-2222-3333-4444-555555555555"

    @Test func configuredDefaultLeadsWithEveryAlternativeBehindIt() async {
        let settings = makeSettings()
        settings.clientId = Self.id
        let model = await makeModel(settings: settings, ownAppViaLoopback: true)
        defer { cleanup(model) }
        #expect(model.addAccountRoutes.initial() == .defaultSignIn)
        #expect(model.addAccountRoutes.alternatives == [.azureCLI, .azurePowerShell, .pinned, .custom])
    }

    @Test func missingDefaultOpensTheListAndPointsAtSettings() async {
        let model = await makeModel(ownAppViaLoopback: true)
        defer { cleanup(model) }
        #expect(model.addAccountRoutes.initial() == .setup)
        #expect(model.addAccountRoutes.settingsCanHelp)
        // First run: the shared app is a setup choice, and the panel welcomes rather than blocks.
        #expect(model.addAccountRoutes.offersSharedApp)
        #expect(model.addAccountRoutes.alternatives == [.azureCLI, .azurePowerShell, .pinned, .custom])
        #expect(model.emptyPanel == .welcome)
    }

    @Test func choosingTheSharedAppMakesItTheDefaultWithoutSigningIn() async throws {
        let model = await makeModel(ownAppViaLoopback: true)
        defer { cleanup(model) }
        try model.applyClientId(AppSettings.sharedClientId)
        #expect(model.usesSharedApp)
        #expect(model.addAccountRoutes.initial() == .defaultSignIn)
        #expect(!model.addAccountRoutes.offersSharedApp)
        #expect(model.identities.isEmpty)
    }

    @Test func ownAppOnlyAndUnconfiguredOffersSetupChoices() async {
        let managed = ManagedConfiguration.load(from: DictionaryManagedSource(["AllowedSignInMethods": ["ownApp"]]))
        let model = await makeModel(managed: managed, ownAppViaLoopback: true)
        defer { cleanup(model) }
        // Only Entra app registrations: the shared app and a pinned one; Settings stays the other way out.
        #expect(model.addAccountRoutes.offersSharedApp)
        #expect(model.addAccountRoutes.alternatives == [.pinned])
        #expect(model.addAccountRoutes.settingsCanHelp)
        #expect(model.emptyPanel == .welcome)
    }

    @Test func firstAccountLandsOnItsHomeTenantAndLaterOnesKeepTheSelection() async {
        let model = await makeModel(ownAppViaLoopback: true)
        defer { cleanup(model) }
        #expect(await model.addAccount(method: .azureCLI))
        let home = model.tenants(for: "new").first { $0.source == .home }
        #expect(home != nil)
        #expect(model.panelSelection == .tenant(home!.id))
        #expect(model.emptyPanel == nil)
        model.select(.allTenants)
        // A second sign-in (the same fake account, so refused) never moves the selection.
        _ = await model.addAccount(method: .azurePowerShell)
        #expect(model.panelSelection == .allTenants)
    }

    @Test func managedRegistrationCannotBeOverridden() async {
        let managed = ManagedConfiguration.load(from: DictionaryManagedSource(
            ["ClientId": Self.id, "AllowedSignInMethods": ["ownApp"]]))
        let model = await makeModel(managed: managed, ownAppViaLoopback: true)
        defer { cleanup(model) }
        let routes = model.addAccountRoutes
        #expect(routes.initial() == .defaultSignIn)
        #expect(!routes.showsOptionsLink && !routes.settingsCanHelp)
        #expect(routes.screen(for: .pinned(Self.id)) == nil)
    }

    @Test func singlePermittedToolOpensItsOwnScreenAndOthersAreRefusedAtSubmit() async {
        let managed = ManagedConfiguration.load(from: DictionaryManagedSource(["AllowedSignInMethods": ["azurePowerShell"]]))
        let model = await makeModel(managed: managed, ownAppViaLoopback: true)
        defer { cleanup(model) }
        #expect(model.addAccountRoutes.initial() == .azurePowerShell)
        #expect(model.addAccountRoutes.initial(preselected: .azureCLI) == .azurePowerShell)
        // A method withheld while its page was open is refused, not swapped for another client.
        #expect(await model.addAccount(method: .azureCLI) == false)
        #expect(model.identities.isEmpty)
    }

    @Test func aFailedSourceIsNamedRetriedAloneAndNeverReadAsNoRoles() async {
        let http = StubHTTPClient()
        let empty = Data(#"{"value":[]}"#.utf8)
        await http.on("GET", "graph.microsoft.com", body: empty)
        await http.on("GET", "management.azure.com", status: 500, body: Data("{}".utf8))
        let model = await makeModel(http: http, online: true, ownAppViaLoopback: true)
        defer { cleanup(model) }
        #expect(await model.addAccount(method: .azureCLI))
        guard let key = model.tenants(for: "new").first(where: { $0.source == .home })?.id else {
            Issue.record("no home tenant"); return
        }
        let partial = model.rolesState(for: key)
        #expect(partial.banner == .partial([.azureResource]))
        // A failed source never reads as "no roles".
        #expect(partial.body == nil)
        guard let tenant = model.tenant(key) else { Issue.record("no tenant"); return }
        #expect(model.emptyRolesText(for: tenant) == "Some roles couldn't load.")

        await http.on("GET", "management.azure.com", body: empty)
        await model.refresh(key, kinds: [.azureResource])
        #expect(model.readFailures[key] == nil)
        #expect(model.rolesState(for: key).body == .noRoles)
        #expect(model.emptyRolesText(for: tenant) == "No roles or groups.")
        var manual = tenant
        manual.discoveryMode = .manualRoles
        #expect(model.emptyRolesText(for: manual) == "No roles configured.")
    }
}

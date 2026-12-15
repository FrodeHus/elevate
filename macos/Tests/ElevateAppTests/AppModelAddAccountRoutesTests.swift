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
        #expect(model.addAccountRoutes.initial() == .options)
        #expect(model.addAccountRoutes.settingsCanHelp)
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
}

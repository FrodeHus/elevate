import Testing
@testable import ElevateCore

@Suite struct AddAccountRoutesTests {
    private func routes(defaultUsable: Bool = false, canPin: Bool = false, cli: Bool = false, powerShell: Bool = false,
                        custom: Bool = false, settingsCanHelp: Bool = false, shared: Bool = false) -> AddAccountRoutes {
        AddAccountRoutes(defaultUsable: defaultUsable, canPin: canPin, azureCLI: cli, azurePowerShell: powerShell,
                         custom: custom, settingsCanHelp: settingsCanHelp, sharedApp: shared)
    }
    private let pin = SignInMethod.pinned("11111111-2222-3333-4444-555555555555")

    @Test func usableDefaultLeadsAndListsOnlyPermittedAlternatives() {
        let all = routes(defaultUsable: true, canPin: true, cli: true, powerShell: true, custom: true)
        #expect(all.initial() == .defaultSignIn)
        #expect(all.showsOptionsLink)
        // The default is never repeated on the options list.
        #expect(all.alternatives == [.azureCLI, .azurePowerShell, .pinned, .custom])
        #expect(routes(defaultUsable: true, cli: true).alternatives == [.azureCLI])
    }

    @Test func managedRegistrationAloneHasNoOptionsLink() {
        // Pinning prohibited and every other method withheld: the default is all there is.
        let managed = routes(defaultUsable: true)
        #expect(managed.initial() == .defaultSignIn)
        #expect(!managed.showsOptionsLink)
        #expect(managed.screen(for: pin) == nil)
    }

    @Test func singleRouteOpensItsOwnScreenWithoutBack() {
        #expect(routes(canPin: true).initial() == .pinned)
        #expect(routes(custom: true).initial() == .custom)
        #expect(routes(cli: true).initial() == .azureCLI)
        #expect(routes(powerShell: true).initial() == .azurePowerShell)
        #expect(routes(cli: true).back(from: .azureCLI) == nil)
        #expect(!routes(cli: true).showsOptionsLink)
    }

    @Test func missingDefaultOpensTheSetupChooserWithTheListBehindIt() {
        let r = routes(canPin: true, cli: true, settingsCanHelp: true)
        #expect(r.initial() == .setup)
        #expect(r.back(from: .setup) == nil)
        #expect(r.back(from: .options) == .setup)
        #expect(r.back(from: .azureCLI) == .options)
        #expect(r.settingsCanHelp)
        // When Settings cannot help (a managed registration), the list itself opens.
        let managed = routes(canPin: true, cli: true)
        #expect(managed.initial() == .options)
        #expect(managed.back(from: .options) == nil)
    }

    @Test func nothingPermittedIsBlocked() {
        let blocked = routes()
        #expect(blocked.initial() == .blocked)
        #expect(!blocked.settingsCanHelp)
        #expect(blocked.back(from: .blocked) == nil)
        // Settings helps only while the default is actually missing.
        #expect(routes(settingsCanHelp: true).settingsCanHelp)
        #expect(!routes(defaultUsable: true, settingsCanHelp: true).settingsCanHelp)
    }

    @Test func validPreselectionIsHonouredAndForbiddenOneIsNot() {
        let r = routes(defaultUsable: true, canPin: true, cli: true)
        #expect(r.initial(preselected: .azureCLI) == .azureCLI)
        #expect(r.initial(preselected: pin) == .pinned)
        #expect(r.initial(preselected: .ownApp) == .defaultSignIn)
        // Forbidden by policy: no screen, and no silent switch to that client.
        #expect(r.screen(for: .azurePowerShell) == nil)
        #expect(r.initial(preselected: .azurePowerShell) == .defaultSignIn)
        #expect(r.initial(preselected: .custom(clientId: "")) == .defaultSignIn)
        // A method that only needs input still has its screen.
        #expect(routes(powerShell: true, custom: true).screen(for: .custom(clientId: "")) == .custom)
        // An unusable default is not honoured either.
        #expect(routes(canPin: true, cli: true).initial(preselected: .ownApp) == .options)
    }

    @Test func backtracking() {
        let r = routes(defaultUsable: true, cli: true)
        #expect(r.back(from: .azureCLI) == .options)
        #expect(r.back(from: .options) == .defaultSignIn)
        #expect(r.back(from: .defaultSignIn) == nil)
    }

    @Test func azureToolsStateTheirLimitBeforeSignIn() {
        for m in [SignInMethod.azureCLI, .azurePowerShell] {
            #expect(m.limitationSummary == "With this sign-in method, Elevate currently supports Azure resource roles only. Entra roles and PIM for Groups are unavailable.")
        }
        #expect(AddAccountScreen.azureCLI.title == "Azure CLI" && AddAccountScreen.azurePowerShell.title == "Azure PowerShell")
    }

    @Test func sharedAppIsASetupChoiceOnlyWhileNoDefaultIsUsable() {
        // First run: the setup chooser offers the shared app; the sign-in routes stay behind "Other sign-in options".
        let firstRun = routes(canPin: true, cli: true, settingsCanHelp: true, shared: true)
        #expect(firstRun.offersSharedApp)
        #expect(firstRun.alternatives == [.azureCLI, .pinned])
        #expect(firstRun.initial() == .setup)
        #expect(firstRun.back(from: .sharedApp) == .setup)
        // With nothing else permitted, the chooser still opens: the organization's app or the shared one.
        let only = routes(settingsCanHelp: true, shared: true)
        #expect(only.initial() == .setup)
        #expect(only.back(from: .sharedApp) == .setup)
        // Once a default is usable, or when the registration is managed, it is not offered.
        #expect(!routes(defaultUsable: true, settingsCanHelp: true, shared: true).offersSharedApp)
        #expect(!routes(settingsCanHelp: false, shared: true).offersSharedApp)
    }

    @Test func emptyPanelPrecedence() {
        let open = routes(settingsCanHelp: true, shared: true)
        // Never a welcome before the saved accounts are read.
        #expect(EmptyPanel.make(loaded: false, startupError: nil, hasAccounts: false, routes: open) == .loading)
        // A startup failure comes before any prompt to sign in, accounts or not.
        #expect(EmptyPanel.make(loaded: true, startupError: "x", hasAccounts: false, routes: open) == .startupError("x"))
        #expect(EmptyPanel.make(loaded: true, startupError: "x", hasAccounts: true, routes: open) == .startupError("x"))
        #expect(EmptyPanel.make(loaded: true, startupError: nil, hasAccounts: true, routes: open) == nil)
        #expect(EmptyPanel.make(loaded: true, startupError: nil, hasAccounts: false, routes: open) == .welcome)
        #expect(EmptyPanel.make(loaded: true, startupError: nil, hasAccounts: false, routes: routes(defaultUsable: true)) == .welcome)
        #expect(EmptyPanel.make(loaded: true, startupError: nil, hasAccounts: false, routes: routes(settingsCanHelp: true)) == .needsSettings)
        #expect(EmptyPanel.make(loaded: true, startupError: nil, hasAccounts: false, routes: routes()) == .unavailable)
    }
}

import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Add account and an account's App registration as pages in Settings → Accounts.
@MainActor
struct AppModelAccountSetupTests {
    @Test func addAccountReturnsToWhereItWasOpenedAndKeepsItsDraftOverAReopen() async {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        let before = model.panelContent
        model.openAddAccount()
        #expect(model.panelContent == .settings && model.settingsTitle == "Add account")
        model.addAccountDraft?.pinnedClientId = "typed"
        model.panelClosed(); model.panelOpened()
        #expect(model.addAccountDraft?.pinnedClientId == "typed" && model.showingSettings)
        // Nothing leaves while a sign-in is in flight.
        model.addAccountDraft?.working = true
        model.closeAddAccount()
        #expect(model.addAccountDraft != nil)
        model.addAccountDraft?.working = false
        while model.addAccountDraft != nil { #expect(model.handleEscape()) }
        #expect(model.panelContent == before)
        // From Settings → Accounts, Back returns to the list.
        model.openSettings(.accounts)
        model.openAddAccount()
        model.closeAddAccount()
        #expect(model.panelContent == .settings && model.settingsTitle == "Accounts")
    }

    @Test func registrationPageStaysWhileSigningInAndLeavesOnBack() async {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        defer { cleanup(model) }
        let id = Sample.identity().id
        model.openRegistrationChange(id)
        #expect(model.shownAccountPage == .registration(id) && model.registrationDraft?.identityId == id)
        model.registrationDraft?.working = true
        model.closeAccountPage()
        #expect(model.shownAccountPage == .registration(id))
        model.registrationDraft?.working = false
        #expect(model.handleEscape())
        #expect(!model.showingSettings && model.registrationDraft == nil)
    }
}

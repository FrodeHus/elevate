import Foundation
import ElevateCore

/// What is typed on the Add account page. Held by the model: the panel closes while the browser
/// or broker has focus, and must come back to the same page with the same input.
struct AddAccountDraft: Equatable {
    /// The page shown, or nil for wherever the routes open.
    var screen: AddAccountScreen?
    // Kept apart so an id typed for one kind of registration never reaches the other.
    var customClientId = ""
    var pinnedClientId = ""
    var showSetup = false
    var error: String?
    /// The method whose sign-in an administrator has yet to approve: shown apart from other failures.
    var consentNeeded: SignInMethod?
    var working = false
}

/// What is chosen on an account's App registration page.
struct RegistrationDraft: Equatable {
    enum Choice: Hashable { case settings, different }
    let identityId: String
    var choice: Choice?
    var clientId = ""
    var error: String?
    var working = false
}

@MainActor
extension AppModel {
    // MARK: Add account

    /// Settings → Accounts → Add account. Opened from outside Settings, backing out returns there.
    /// A sign-in already in flight keeps its page: opening again shows it rather than starting over.
    func openAddAccount() {
        let fromOutside = !showingSettings
        openSettings(.accounts)
        if addAccountDraft?.working != true {
            addAccountDraft = AddAccountDraft(customClientId: rememberedCustomClientId, pinnedClientId: rememberedPinnedClientId)
        }
        accountPageReturnsToCaller = fromOutside
    }

    /// Leaves the page; never while a sign-in is in flight.
    func closeAddAccount() {
        guard addAccountDraft?.working != true else { return }
        addAccountDraft = nil
        if accountPageReturnsToCaller { closeSettings() }
    }

    /// Signs the account in. The page closes on success; a failure or a cancelled sign-in stays on
    /// the page with what was typed. Never retried on its own.
    func submitAddAccount(_ method: SignInMethod) async {
        guard var draft = addAccountDraft, !draft.working else { return }
        draft.working = true
        draft.error = nil
        draft.consentNeeded = nil
        addAccountDraft = draft
        let previousNotice = notice
        // The model rechecks policy and availability itself and never substitutes a method.
        let added = await addAccount(method: method)
        guard addAccountDraft != nil else { return }   // Settings was closed meanwhile: nothing to report on
        addAccountDraft?.working = false
        if added {
            closeAddAccount()
        } else {
            // Consent is told apart from other failures: a sign-in nobody approved is not "no roles".
            if notice == PIMError.consentRequired.userMessage { addAccountDraft?.consentNeeded = method } else { addAccountDraft?.error = notice }
            notice = previousNotice
        }
    }

    /// One Back step: the previous Add account page, then out.
    func addAccountBack() {
        guard let draft = addAccountDraft, !draft.working else { return }
        let current = draft.screen ?? addAccountRoutes.initial()
        if let back = addAccountRoutes.back(from: current) {
            addAccountDraft?.screen = back
            addAccountDraft?.error = nil
            addAccountDraft?.consentNeeded = nil
            addAccountDraft?.showSetup = false
        } else {
            closeAddAccount()
        }
    }

    /// Whether Add account or an account's App registration is what Settings shows: only then does
    /// a closing panel keep Settings for the sign-in to come back to.
    var accountSetupOnScreen: Bool {
        guard showingSettings, shownSettingsSection == .accounts else { return false }
        if let page = shownAccountPage {
            if case .registration(let id) = page { return registrationDraft?.identityId == id }
            return false
        }
        return addAccountDraft != nil
    }

    // MARK: App registration

    /// A switch already in flight keeps its page: opening any account's registration shows that one.
    func openRegistrationChange(_ identityId: String) {
        if let busy = registrationDraft, busy.working {
            openAccountPage(.registration(busy.identityId))
            return
        }
        var draft = RegistrationDraft(identityId: identityId)
        if case .pinnedApp(let id) = identity(identityId)?.signInMethod { draft.clientId = id } else { draft.clientId = rememberedPinnedClientId }
        openAccountPage(.registration(identityId))   // first: opening Settings clears a draft that is not signing in
        registrationDraft = draft
    }

    /// Signs the account in with the chosen registration and saves the switch only if the same
    /// account signed in. The page closes on success; otherwise it stays with the reason.
    func submitRegistrationChange(to target: SignInMethod) async {
        guard var draft = registrationDraft, !draft.working, let identity = identity(draft.identityId) else { return }
        draft.working = true
        draft.error = nil
        registrationDraft = draft
        let previousNotice = notice
        let changed = await changeSignInRegistration(identity, to: target)
        guard registrationDraft?.identityId == identity.id else { return }
        registrationDraft?.working = false
        if changed {
            if case .registration(identity.id) = accountPage { closeAccountPage() } else { registrationDraft = nil }
        } else {
            registrationDraft?.error = notice
            notice = previousNotice
        }
    }
}

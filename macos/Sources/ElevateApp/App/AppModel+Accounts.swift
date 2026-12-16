import Foundation
import ElevateCore

@MainActor
extension AppModel {
    // MARK: Sign-in methods

    /// Fixed sign-in methods offered by "Add account…" (a custom client id is typed there).
    /// `.ownApp` is listed even when unconfigured; the view disables it and explains why. A method
    /// the organization does not permit is not listed at all.
    var availableMethods: [SignInMethod] { SignInMethod.builtIn.filter { isMethodAllowed($0) } }

    /// Whether the "Other app (browser sign-in)" row is offered; the client id typed into it does not change
    /// the answer, since the managed allow-list names kinds of method, not registrations.
    var isCustomMethodAllowed: Bool { isMethodAllowed(.custom(clientId: "")) }

    /// The custom client id used last time, for prefilling the add-account dialog.
    var rememberedCustomClientId: String { settings.customClientId }

    /// The last client id typed into "Use a different registration", for prefilling Add account.
    var rememberedPinnedClientId: String { settings.pinnedClientId }

    /// Whether an account can use an Entra app registration of its own: the organization allows
    /// the method and has not fixed the client id, and this build has a way to sign in with it.
    var canPin: Bool {
        isMethodAllowed(.ownApp) && !settings.isClientIdManaged && (pinnedMSAL != nil || ownAppViaLoopback)
    }

    /// Whether "Change app registration…" (or, for an account not already an Entra app
    /// registration, "Upgrade to Entra app registration…") should be offered for `identity`: some
    /// target is actually reachable, whatever the account's current method — the Settings
    /// registration (when it differs from the current method) or, unless the client id is
    /// managed, a pinned one.
    func canChangeRegistration(for identity: Identity) -> Bool {
        let toSettings = isAvailable(.ownApp) && identity.signInMethod != .ownApp
        return toSettings || canPin
    }

    /// Which Add account screens policy and configuration permit right now. Read live, so a
    /// policy change while the dialog is open shows on the next render and at submit.
    var addAccountRoutes: AddAccountRoutes {
        AddAccountRoutes(defaultUsable: isAvailable(.ownApp), canPin: canPin,
                         azureCLI: isAvailable(.azureCLI), azurePowerShell: isAvailable(.azurePowerShell),
                         custom: isCustomMethodAllowed,
                         settingsCanHelp: isMethodAllowed(.ownApp) && !settings.isClientIdManaged,
                         // `canPin` is the same test: the registration may change and this build has a transport for it.
                         sharedApp: canPin)
    }

    /// How far a tenant's roles can be trusted: before its first read, after an empty one, in part, offline.
    func rolesState(for key: TenantKey) -> TenantRolesState {
        TenantRolesState(everRead: roles[key] != nil, reading: busy.contains(key), online: isOnline,
                         roleCount: roles(for: key).count, failed: Array((readFailures[key] ?? [:]).keys),
                         narrowing: isNarrowing || panelTab != .all, lastRead: rolesReadAt[key])
    }

    /// What a tenant's list says when it has no rows. Never "no roles" for a tenant not read yet,
    /// nor for one whose read failed in part.
    func emptyRolesText(for tenant: TenantContext) -> String {
        if isNarrowing { return "No matches." }
        let state = rolesState(for: tenant.id)
        switch state.body {
        case .checking: return "Checking your roles…"
        case .notChecked: return "Roles not checked yet."
        default: break
        }
        if case .partial = state.banner { return "Some roles couldn't load." }
        return switch (panelTab, tenant.discoveryMode) {
        case (.all, .manualRoles): "No roles configured."
        case (.all, _): "No roles or groups."
        case (.groups, _): "No groups."
        case (.apps, _): "No app roles."
        case (.azure, .manualRoles): "No roles configured."
        case (.azure, _): tenant.azureUnavailableReason ?? "No Azure resource roles."
        case (.roles, .manualRoles): "No roles configured."
        case (.roles, .automatic):
            entraViewOnlyReason(for: tenant.id) != nil
                ? "This account supports Azure resource roles only; see the Azure tab."
                : "No Entra roles."
        }
    }

    /// The consent page for `method`'s registration in an unknown tenant, for a sign-in an
    /// administrator has not approved yet. First-party apps have none: they are Microsoft's.
    func signInConsentURL(for method: SignInMethod) -> URL? {
        guard method.isOwnApp, let clientId = effectiveClientId(for: method) else { return nil }
        return adminConsentURL(tenantSegment: "organizations", clientId: clientId)
    }

    /// What the panel shows instead of roles, or nil when it shows them.
    var emptyPanel: EmptyPanel? {
        EmptyPanel.make(loaded: stateLoaded, startupError: startupError, hasAccounts: !identities.isEmpty, routes: addAccountRoutes)
    }

    /// How Add account and the Change app registration sheet name the Settings registration.
    var settingsRegistrationLabel: String {
        if settings.isClientIdManaged { return "managed by your organization" }
        if usesSharedApp { return "shared Elevate app" }
        guard let id = effectiveClientId(for: .ownApp) else { return "not configured" }
        return "\(id.prefix(8))…"
    }

    func matchesSettingsClientId(_ raw: String) -> Bool {
        guard let id = effectiveClientId(for: .ownApp) else { return false }
        return SignInMethod.normalizedClientId(id) == SignInMethod.normalizedClientId(raw)
    }

    /// Whether any request for the account is running, so its registration must not change now.
    func isAccountBusy(_ identityId: String) -> Bool {
        inFlight.contains { $0.identityId == identityId } || busy.contains { $0.identityId == identityId }
    }

    /// The loopback provider holding `method`'s refresh tokens, or nil when MSAL holds them.
    func loopbackStore(for method: SignInMethod) -> LoopbackTokenProvider? {
        switch method {
        case .ownApp: ownAppLoopbackProvider
        case .pinnedApp(let id): ownAppViaLoopback ? loopback.provider(clientId: id, reportedMethod: method) : nil
        default: loopback.provider(for: method)
        }
    }

    /// Whether a method can be used right now. A custom method needs a well-formed client id.
    ///
    /// `.ownApp` needs a client id and a transport for it: MSAL on a signed build, or — when MSAL
    /// is unusable because the build is ad-hoc signed and cannot read its shared data-protection
    /// keychain group (`errSecMissingEntitlement`, -34018) — the loopback flow over the same
    /// client id. `isConfigured` already covers both.
    func isAvailable(_ method: SignInMethod) -> Bool {
        guard isMethodAllowed(method) else { return false }
        return switch method {
        case .ownApp: isConfigured
        case .pinnedApp(let id): canPin && AppSettings.isValidClientId(id)
        case .custom(let id): AppSettings.isValidClientId(id)
        default: method.clientId != nil
        }
    }

    /// Names the token store `method`'s refresh token would be kept in: a loopback keychain item,
    /// keyed by client id, or an MSAL account, keyed by its normalised client id. Two methods that
    /// return the same key share one cache slot and one refresh token; nil means `method` has no
    /// usable store at all (an Entra app registration form on a signed build with no effective
    /// client id).
    private func tokenStoreKey(for method: SignInMethod) -> String? {
        if let id = loopbackClientId(for: method) { return "loopback:\(id)" }
        guard method.usesMSAL, !ownAppViaLoopback, let id = effectiveClientId(for: method) else { return nil }
        return "msal:\(SignInMethod.normalizedClientId(id))"
    }

    /// Whether a sign-in that returned `signedIn` (instead of the account being waited for) is a
    /// listed account's own session: same user, and the same token store as that account uses.
    /// Discarding it would then delete the listed account's fresh token.
    private func isListedSession(_ signedIn: Identity) -> Bool {
        guard let listed = state.identities.first(where: { $0.id == signedIn.id }),
              let key = tokenStoreKey(for: signedIn.signInMethod) else { return false }
        return key == tokenStoreKey(for: listed.signInMethod)
    }

    /// Shown when a pinned account is asked to sign in while the organization fixes the client id.
    static let managedPinnedNotice = "Your organization manages the app registration. Change this account to it with Change app registration, or sign it out."

    /// The client id `method`'s loopback keychain store uses, or nil when it keeps its tokens in
    /// MSAL's cache instead (either Entra app registration form on a signed build).
    private func loopbackClientId(for method: SignInMethod) -> String? {
        guard method.usesMSAL else { return method.clientId }
        guard ownAppViaLoopback else { return nil }
        return effectiveClientId(for: method)
    }

    // MARK: Accounts

    /// Signs in with `method` and adds the resulting account, its home tenant and its roles.
    /// Sets `notice` and leaves the state untouched when the sign-in fails. Returns whether an
    /// account was actually added (a saved-refresh-token warning still counts as success).
    @discardableResult
    func addAccount(method: SignInMethod = .ownApp) async -> Bool {
        guard isMethodAllowed(method) else {
            notice = Self.disallowedMethodNotice
            logError("Add account (\(method.displayName)): \(Self.disallowedMethodNotice)")
            return false
        }
        guard isAvailable(method) else {
            switch method {
            case .ownApp: notice = "Complete initial setup first"
            case .pinnedApp: notice = canPin ? "Enter the registration's application (client) ID as a GUID" : "Your own app registration is unavailable in this build"
            case .custom: notice = "Enter the other app's application (client) ID as a GUID"
            default: notice = "That sign-in method is unavailable"
            }
            logError("Add account (\(method.displayName)): \(notice ?? "unavailable")")
            return false
        }
        if case .custom(let id) = method { settings.customClientId = id }
        if case .pinnedApp(let id) = method { settings.pinnedClientId = id }
        // The first account lands on its home tenant, unless the user moved elsewhere meanwhile.
        let firstAccount = state.identities.isEmpty
        let selectionBefore = panelSelection
        signInsInFlight += 1
        defer { signInsInFlight -= 1 }
        do {
            let identity = try await tokens.signIn(method: method)
            // The same account under a different method would fight over the same rows and tenants.
            if let existing = state.identities.first(where: { $0.id == identity.id }), existing.signInMethod != method {
                notice = "This account is already added with \(existing.signInMethod.detailedName)"
                logError("Add account: already added with \(existing.signInMethod.displayName)")
                // Discard the sign-in we just made, but only when it does not share a token store
                // with the account that is already there: refresh tokens are keyed
                // "<clientId>|<identityId>", so on an unsigned build the `.ownApp` stand-in and a
                // `.custom` account over the same Settings client id are the *same* keychain item,
                // and a pinned id equal to the Settings id is the same MSAL account on a signed
                // build — either way, signing out would delete the existing account's token.
                let added = tokenStoreKey(for: method)
                if added == nil || added != tokenStoreKey(for: existing.signInMethod) {
                    await discardCachedSignIn(identity)
                }
                return false
            }
            if !state.identities.contains(where: { $0.id == identity.id }) {
                state.identities.append(identity)
            }
            // The own-app method keeps its refresh token in the Keychain too when it runs through
            // the loopback flow, so its save failures must be surfaced the same way.
            let store = loopbackStore(for: method)
            if let failure = await store?.persistenceError() {
                notice = "Signed in, but the refresh token could not be saved to the Keychain: \(failure). You will be asked to sign in again after restart."
                logError("Refresh token not saved to the Keychain: \(failure)")
            }
            let homeKey = TenantKey(identityId: identity.id, tenantId: identity.homeTenantId)
            if tenant(homeKey) == nil {
                let name = (try? await discovery.tenantDisplayName(identity: identity, tenantId: identity.homeTenantId)) ?? identity.homeTenantId
                state.upsertTenant(TenantContext(identityId: identity.id, tenantId: identity.homeTenantId, displayName: name, source: .home))
            }
            persist()
            if firstAccount, panelSelection == selectionBefore, tenant(homeKey) != nil { select(.tenant(homeKey)) }
            await refresh(homeKey)
            await trackPinnedTenants(identityId: identity.id)
            return true
        } catch {
            let message = (error as? PIMError)?.userMessage ?? error.localizedDescription
            notice = message
            logError("Add account (\(method.displayName)): \(message)")
            return false
        }
    }

    /// The account that signed in is the one listed: the same home account id and, for an account
    /// imported from a file, the same home tenant. Never matched by UPN.
    static func isSameAccount(_ signedIn: Identity, _ listed: Identity) -> Bool {
        signedIn.id == listed.id && (listed.isConnected || signedIn.homeTenantId.lowercased() == listed.homeTenantId.lowercased())
    }

    /// An imported account has signed in as itself: from now on it is an ordinary account.
    func markConnected(_ identityId: String) {
        guard let i = state.identities.firstIndex(where: { $0.id == identityId }), state.identities[i].state != nil else { return }
        state.identities[i].state = nil
        persist()
    }

    /// Whether `identityId` is kept in the list without a usable saved sign-in.
    func needsSignIn(_ identityId: String) -> Bool { signInNeeded.contains(identityId) }

    /// Signs an account marked `signInNeeded` in again with the method it was added with, keeping
    /// its tenants and configured roles. Sets `notice` and keeps the flag when the sign-in fails or
    /// the browser comes back with a different account. Returns whether the account is usable again.
    @discardableResult
    func retrySignIn(_ identity: Identity) async -> Bool {
        let method = identity.signInMethod
        guard isMethodAllowed(method) else {
            notice = Self.disallowedMethodNotice
            logError("Sign in again (\(method.displayName)): \(Self.disallowedMethodNotice)")
            return false
        }
        if case .pinnedApp = method, settings.isClientIdManaged {
            notice = Self.managedPinnedNotice
            logError("Sign in again (\(method.displayName)): the app registration is managed by your organization")
            return false
        }
        guard isAvailable(method) else {
            notice = method == .ownApp ? "Complete initial setup first" : "That sign-in method is unavailable"
            logError("Sign in again (\(method.displayName)): \(notice ?? "unavailable")")
            return false
        }
        signInsInFlight += 1
        defer { signInsInFlight -= 1 }
        do {
            let signedIn = try await tokens.signIn(method: method)
            guard Self.isSameAccount(signedIn, identity) else {
                // A different account came back. Its token is keyed by its own id, so discarding it
                // cannot touch the one we were waiting for — but it may be another listed account
                // that has just signed in again (after a Settings client id change many need to),
                // and its fresh session must stay.
                if !isListedSession(signedIn) {
                    await discardCachedSignIn(signedIn)
                }
                notice = "Signed in as \(signedIn.upn), but \(identity.upn) was expected. Sign out \(identity.upn) if you no longer need it."
                logError("Sign in again: got \(signedIn.upn), expected \(identity.upn)")
                return false
            }
            signInNeeded.remove(identity.id)
            markConnected(identity.id)
            let store = loopbackStore(for: method)
            if let failure = await store?.persistenceError() {
                notice = "Signed in, but the refresh token could not be saved to the Keychain: \(failure). You will be asked to sign in again after restart."
                logError("Refresh token not saved to the Keychain: \(failure)")
            } else {
                notice = nil
            }
            await refreshTenants(of: identity.id)
            return true
        } catch {
            let message = (error as? PIMError)?.userMessage ?? error.localizedDescription
            notice = message
            logError("Sign in again (\(method.displayName)): \(message)")
            return false
        }
    }

    /// Moves an account to an Entra app registration — a pinned client id or the Settings one —
    /// keeping its tenants, configured roles, profiles and role memory. The current method can be
    /// anything (Azure CLI, Azure PowerShell, a custom app, or already an Entra app registration);
    /// only the target is restricted. The change is saved only after the same user has signed in
    /// with the new registration; a cancelled sign-in or a different account changes nothing. Sets
    /// `notice` on failure.
    @discardableResult
    func changeSignInRegistration(_ identity: Identity, to method: SignInMethod) async -> Bool {
        let current = identity.signInMethod
        guard method.isOwnApp else {
            notice = "Only an Entra app registration can be chosen here"
            return false
        }
        // An imported account still signs in to prove it is the same one.
        guard method != current || !identity.isConnected else { return true }
        // Under a managed client id an account may still move *to* the managed registration.
        if case .pinnedApp = method, settings.isClientIdManaged {
            notice = "The app registration is managed by your organization"
            logError("Change registration: \(notice ?? "")")
            return false
        }
        guard isAvailable(method) else {
            notice = method == .ownApp ? "Configure a client ID in Settings first" : "Enter the application (client) ID as a GUID"
            logError("Change registration: \(notice ?? "")")
            return false
        }
        guard !isAccountBusy(identity.id) else {
            notice = "Wait for this account's requests to finish"
            return false
        }
        // The interactive sign-in below can take minutes; capture what could go stale while the
        // browser is up, and re-check it once the user comes back before committing anything.
        let generation = configGeneration
        let oldStoreKey = tokenStoreKey(for: current)
        // `applyClientId` may replace `tokens` while the browser is up; a session made through
        // this provider must be discarded through it too, or it is orphaned in the old client's cache.
        let provider = tokens
        if case .pinnedApp(let id) = method { settings.pinnedClientId = id }
        signInsInFlight += 1
        defer { signInsInFlight -= 1 }
        do {
            let signedIn = try await provider.signIn(method: method)
            guard Self.isSameAccount(signedIn, identity) else {
                // Keep a session that belongs to another account already in the list.
                if !isListedSession(signedIn) {
                    await discardCachedSignIn(signedIn, via: provider)
                }
                notice = "Signed in as \(signedIn.upn), but \(identity.upn) was expected. Nothing was changed."
                logError("Change registration: got \(signedIn.upn), expected \(identity.upn)")
                return false
            }
            let newStoreKey = tokenStoreKey(for: method)
            // Re-check everything the guards above already checked: the client id, an in-flight
            // request or the account itself may have changed while the browser was open.
            guard configGeneration == generation, !isAccountBusy(identity.id), isAvailable(method),
                let index = state.identities.firstIndex(where: { $0.id == identity.id }) else {
                if newStoreKey == nil || newStoreKey != oldStoreKey {
                    await discardCachedSignIn(signedIn, via: provider)
                }
                notice = "Something changed while you were signing in. Nothing was changed; try again."
                logError("Change registration: state changed while \(identity.upn) was signing in")
                return false
            }
            let old = state.identities[index]
            state.identities[index].signInMethod = method
            state.identities[index].state = nil
            // Upgrading from a limited method: the flags it left behind (view-only Entra, blocked
            // groups/Azure reads, a discovery error) no longer apply, and its cached policies were
            // learned under a method that could not activate what they cover.
            if !current.isOwnApp {
                for key in tenants(for: identity.id).map(\.id) { resetDiscoveryFlags(key) }
                tokenHintAccounts.removeAll { $0 == identity.id }
            }
            persist()
            if newStoreKey == nil || newStoreKey != oldStoreKey {
                await discardCachedSignIn(old)
            }
            dropRuntime(identity.id)
            signInNeeded.remove(identity.id)
            if let failure = await loopbackStore(for: method)?.persistenceError() {
                notice = "Signed in, but the refresh token could not be saved to the Keychain: \(failure). You will be asked to sign in again after restart."
                logError("Refresh token not saved to the Keychain: \(failure)")
            } else {
                notice = nil
            }
            await refreshTenants(of: identity.id)
            return true
        } catch {
            let message = (error as? PIMError)?.userMessage ?? error.localizedDescription
            notice = message
            logError("Change registration (\(method.displayName)): \(message)")
            return false
        }
    }

    /// Reads every tenant of an account again, clearing their errors first.
    func refreshTenants(of identityId: String) async {
        let keys = tenants(for: identityId).map(\.id)
        for key in keys { tenantErrors[key] = nil; readFailures[key] = nil }
        let generation = configGeneration
        await withTaskGroup(of: Void.self) { group in
            for key in keys {
                group.addTask {
                    guard await self.configGeneration == generation else { return }
                    await self.refresh(key)
                }
            }
        }
    }

    func signOut(_ identity: Identity) {
        Task {
            try? await tokens.signOut(identity)
            forgetIdentity(identity.id)
            persist()
        }
    }

    // MARK: Tenants

    func addTenant(identityId: String, domainOrId: String) async throws {
        let generation = configGeneration
        guard let identity = self.identity(identityId) else { throw PIMError.unexpected(status: 0, body: "Unknown identity") }
        let tenantId = try await discovery.resolveTenantId(domainOrId: domainOrId)
        guard generation == configGeneration else { return }
        guard isTenantAllowed(tenantId) else {
            throw PIMError.unexpected(status: 0, body: Self.disallowedTenantMessage(domainOrId))
        }
        let key = TenantKey(identityId: identityId, tenantId: tenantId)
        if let tracked = tenant(key) {
            throw PIMError.unexpected(status: 0, body: "\(tracked.displayName) is already tracked for \(identity.upn)")
        }
        let name = (try? await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: tenantId, scopes: [GraphScopes.userRead]) { @Sendable in
            try await discovery.tenantDisplayName(identity: identity, tenantId: tenantId)
        }) ?? domainOrId
        guard generation == configGeneration else { return }
        state.upsertTenant(TenantContext(identityId: identityId, tenantId: tenantId, displayName: name, source: .manual))
        persist()
        await refresh(key)
    }

    func discoverTenants(identityId: String) async throws -> [DiscoveredTenant] {
        guard let identity = self.identity(identityId) else { return [] }
        return try await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: identity.homeTenantId, scopes: ArmScopes.all) { @Sendable in
            try await discovery.discoverTenants(identity: identity)
        }
    }

    func trackTenants(identityId: String, tenants: [DiscoveredTenant]) async {
        let generation = configGeneration
        let tenants = tenants.filter { isTenantAllowed($0.tenantId) }
        for t in tenants {
            let key = TenantKey(identityId: identityId, tenantId: t.tenantId)
            guard tenant(key) == nil else { continue }
            state.upsertTenant(TenantContext(identityId: identityId, tenantId: t.tenantId, displayName: t.displayName, source: .discovered))
        }
        persist()
        let keys = tenants.map { TenantKey(identityId: identityId, tenantId: $0.tenantId) }
        await withTaskGroup(of: Void.self) { group in
            for key in keys {
                group.addTask {
                    guard await self.configGeneration == generation else { return }
                    await self.refresh(key)
                }
            }
        }
    }

    func removeTenant(_ key: TenantKey) {
        guard !isPinnedTenant(key) else {
            notice = Self.pinnedTenantNotice
            return
        }
        forgetTenant(key)
        persist()
    }

    /// Drops one tenant and everything derived from it, without saving: the callers that remove
    /// several at once persist the result themselves.
    // internal for AppModel+Managed
    func forgetTenant(_ key: TenantKey) {
        declinedTenants.remove(key)
        state.removeTenant(key)
        roles[key] = nil
        selection = selection.filter { $0.tenantKey != key }
        active.removeAll { $0.roleKey.tenantKey == key }
        dropApprovals { $0 == key }
        dropPolicies { $0.tenantKey == key }
        pruneActivationSessions()
    }

    func retryDiscovery(_ key: TenantKey) async {
        declinedTenants.remove(key)
        resetDiscoveryFlags(key)
        persist()
        await refresh(key)
    }

    /// Clears everything a past discovery failure or a limited sign-in method left on a tenant:
    /// its discovery mode, last error, and the per-surface unavailable reasons, and drops its
    /// cached policies (learned under whatever was blocking discovery). Does not persist or
    /// refresh; callers do that once they are done touching state.
    func resetDiscoveryFlags(_ key: TenantKey) {
        guard var t = self.tenant(key) else { return }
        t.discoveryMode = .automatic
        t.lastDiscoveryError = nil
        t.azureUnavailableReason = nil
        t.groupsUnavailableReason = nil
        t.entraActivation = nil
        signInCapabilities[key] = nil
        dropPolicies { $0.tenantKey == key }
        state.upsertTenant(t)
    }
}

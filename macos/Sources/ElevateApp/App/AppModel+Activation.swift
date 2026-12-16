import Foundation
import ElevateCore

enum DeactivationPhase: Hashable {
    case working, succeeded, failed(String), blocked(String)
}

@MainActor
extension AppModel {
    // MARK: Entra activation capability

    /// Why Entra roles in this tenant are view-only, or nil when they can be activated.
    /// A tenant that has been probed answers from what the token service reported; otherwise the
    /// sign-in method's assumed capabilities decide, so a first-party account is view-only from the moment it is added.
    func entraViewOnlyReason(for key: TenantKey) -> String? {
        guard let identity = identity(key.identityId) else { return nil }
        if let support = tenant(key)?.entraActivation { return support.reason }
        return identity.signInMethod.entraViewOnlyReason
    }

    /// Whether the account may activate this role in its tenant. Azure and group roles always may;
    /// Entra roles depend on `entraViewOnlyReason(for:)`.
    func canActivate(_ key: RoleKey) -> Bool {
        key.scope.kind != .entraDirectory || entraViewOnlyReason(for: key.tenantKey) == nil
    }

    /// What the token service reported for this tenant's token for `scopes`' resource. Silent only:
    /// never prompts, and `.unknown` when no token is at hand or the service reported no scopes.
    /// The token itself is not read.
    // internal for AppModel+Refresh
    func capabilities(identity: Identity, tenantId: String, scopes: [String] = GraphScopes.all) async -> SignInCapabilities {
        guard (try? await tokens.accessToken(identity: identity, tenantId: tenantId, scopes: scopes)) != nil else { return .unknown }
        return SignInCapabilities(granted: await tokens.grantedScopes(identity: identity, tenantId: tenantId, scopes: scopes))
    }

    /// Whether the account's sign-in holds a scope that permits Entra activation here; nil when
    /// there is no evidence, in which case the caller keeps what it knew.
    // internal for AppModel+Refresh
    func probeEntraActivation(identity: Identity, tenantId: String) async -> EntraActivationSupport? {
        switch await capabilities(identity: identity, tenantId: tenantId).entraActivation {
        case .unknown: return nil
        case .available: return .supported
        case .unavailable:
            let reason = identity.signInMethod.entraViewOnlyReason
                ?? "The app registration used for this account (\(identity.signInMethod.displayName)) was not granted RoleAssignmentSchedule.ReadWrite.Directory in this tenant, so it supports activation of Azure resource roles only here; Entra roles are listed but cannot be activated."
            return .unsupported(reason: reason)
        }
    }

    /// Whether the sign-in holds the entitlement scope in this tenant. nil when there is no
    /// evidence, so the caller keeps the previous answer.
    func probeAccessPackages(identity: Identity, tenantId: String) async -> Bool? {
        switch await capabilities(identity: identity, tenantId: tenantId, scopes: EntitlementScopes.all).accessPackages {
        case .unknown: nil
        case .available: true
        case .unavailable: false
        }
    }

    // MARK: Activation

    /// Why an ordinary activation leaves this role out, or nil when it can be asked for. Access that
    /// exists, or a request that is still open, is never touched by anything but its own action.
    func activationSkipReason(_ key: RoleKey) -> String? {
        if inFlight.contains(key) { return "Request in progress" }
        // An imported account acts only after the same account has signed in here; say so rather than drop it.
        if identity(key.identityId)?.isConnected == false { return "Sign in to this account first" }
        if !canActivate(key) { return "View-only" }
        for a in active.instances(for: key) {
            switch a.status {
            case .active: return "Already active"
            case .pendingApproval: return "Awaiting approval"
            case .pendingProvisioning: return "Provisioning"
            case .scheduled: return "Scheduled"
            case .failed: continue
            }
        }
        return nil
    }

    /// Activates the requests. Never ends access: a role that is active, waiting, scheduled or in
    /// flight is left out, whatever the caller reviewed. Returns the outcomes of the requests that
    /// were sent; empty when the run was abandoned because the configuration changed under it.
    @discardableResult
    func activate(_ requested: [ActivationRequest], profileRunId: UUID? = nil) async -> [ActivationOutcome] {
        await dispatch(requested, profileRunId: profileRunId, replacing: nil)
    }

    /// The one path that ends access: ends exactly `id`, the assignment the user confirmed, then
    /// asks for the role again. Nothing is ended when `id` is gone, expired, or no longer the only one.
    @discardableResult
    func extend(_ request: ActivationRequest, replacing id: AssignmentID) async -> [ActivationOutcome] {
        guard id.roleKey == request.roleKey else { return [] }
        return await dispatch([request], profileRunId: nil, replacing: id)
    }

    static let extensionTargetChanged = "This assignment changed since you reviewed it. Nothing was ended. Refresh and review again."

    private func dispatch(_ requested: [ActivationRequest], profileRunId: UUID?, replacing: AssignmentID?) async -> [ActivationOutcome] {
        // Read here, after every caller's preflight: another run may have finished while it yielded.
        var seen: Set<RoleKey> = []
        let requests = requested.filter { request in
            guard seen.insert(request.roleKey).inserted, !inFlight.contains(request.roleKey) else { return false }
            // An imported account acts only after the same account has signed in here.
            guard identity(request.roleKey.identityId)?.isConnected == true else { return false }
            return replacing != nil || activationSkipReason(request.roleKey) == nil
        }
        let generation = configGeneration
        // An extension's refusals must outlive this call: the form reads them from `progress`.
        var refused: PIMError?
        for r in requests {
            progress[r.roleKey] = nil; deactivationProgress[r.roleKey] = nil; recentlyDeactivated[r.roleKey] = nil; deactivated[r.roleKey] = nil
            inFlight.insert(r.roleKey)
        }
        defer { for r in requests { inFlight.remove(r.roleKey) } }
        var extended: [RoleKey: ActiveAssignment] = [:]
        if let replacing, let r = requests.first {
            let key = r.roleKey
            if let existing = active.instance(replacing), existing.status == .active, !active.hasSeveralActive(key),
               !active.isAmbiguous(existing), existing.endDateTime.map({ $0 > .now }) ?? true,
               let identity = self.identity(key.identityId) {
                do {
                    try await coordinator.deactivate(existing, identity: identity)
                    guard generation == configGeneration else { return [] }
                    active.remove(existing.id)
                    extended[key] = existing
                } catch {
                    guard generation == configGeneration else { return [] }
                    let message = (error as? PIMError)?.userMessage ?? error.localizedDescription
                    tenantErrors[key.tenantKey] = message
                    refused = .unexpected(status: 0, body: "Could not end access: \(message) No replacement was requested. Refresh to verify the original assignment.")
                    // Whether the old assignment still stands is the service's to say.
                    Task { await self.refresh(key.tenantKey, interactive: false) }
                }
            } else {
                refused = .unexpected(status: 0, body: active.hasSeveralActive(key) ? ActiveStore.extendNeedsOneAssignment : Self.extensionTargetChanged)
            }
            if let refused {
                progress[key] = .failed(refused)
                logError("\(summaryName(for: key)): \(refused.userMessage)")
                return []
            }
        }
        let attempted = requests

        let outcomes = await coordinator.activate(attempted, identities: state.identities) { outcome in
            // This hop can land after the final loop below, which is authoritative; only fill a gap.
            Task { @MainActor in
                guard generation == self.configGeneration else { return }
                if let profileRunId { self.recordProfileOutcome(outcome, runId: profileRunId) }
                if self.progress[outcome.roleKey] == nil { self.progress[outcome.roleKey] = outcome.result }
            }
        }
        guard generation == configGeneration else { return [] }
        var consentBlocked: Set<TenantKey> = []
        var lostEligibility: Set<TenantKey> = []
        for outcome in outcomes {
            if let profileRunId { recordProfileOutcome(outcome, runId: profileRunId) }
            progress[outcome.roleKey] = outcome.result
            guard let request = attempted.first(where: { $0.roleKey == outcome.roleKey }) else { continue }
            switch outcome.result {
            case .activated(let a), .pendingApproval(let a), .scheduled(let a):
                // A manual Azure role is keyed by role name; the provider answers with the resolved
                // definition id, so move the stored role, its memory and its row onto that key.
                if a.roleKey != request.roleKey { rekey(from: request.roleKey, to: a.roleKey) }
                active[a.roleKey] = a
                state.roleUsage.markUsed(a.roleKey, direct: profileRunId == nil, now: usageNow())
                state.remember(roleKey: a.roleKey, justification: request.justification, duration: request.duration)
                // Activated some other way (quick activate, a profile run, the window): a draft for it is moot.
                dropActivationSession(request.roleKey)
                if let old = extended[request.roleKey], a.status != .active {
                    // The old access is gone whatever a read begun before the removal says, and the
                    // new one is not here yet: said outright, since the row now only reads "pending".
                    deactivated[request.roleKey] = (old, .now)
                    notice = "\(summaryName(for: request.roleKey)): access ended. The new request is \(a.status == .scheduled ? "scheduled" : "awaiting approval")."
                }
            case .failed(let error):
                // The failed request's own leftovers go; another instance that is still active stays.
                active.removeAll { $0.roleKey == request.roleKey && $0.status != .active }
                logError("\(summaryName(for: request.roleKey)): \(error.userMessage)")
                if let old = extended[request.roleKey] {
                    // The role is off now, whatever a read begun before the deactivation says.
                    deactivated[request.roleKey] = (old, .now)
                    progress[request.roleKey] = .failed(.unexpected(status: 0, body: "Access ended · Replacement failed: \(error.userMessage) Review eligibility before making a new request."))
                }
                // Typically a row from the launch cache for a role the user has since lost: say so, and re-read the list.
                if error == .notEligible {
                    let ineligible = "You are no longer eligible for this role. The role list is being refreshed."
                    // An extension already ended the old access: that stays said.
                    progress[request.roleKey] = .failed(.unexpected(status: 0, body: extended[request.roleKey] == nil ? ineligible : "Access ended · \(ineligible)"))
                    lostEligibility.insert(request.roleKey.tenantKey)
                }
                // Spec §8 step 4: an activation refused for consent puts the tenant in manual mode.
                if error == .consentRequired { consentBlocked.insert(request.roleKey.tenantKey) }
                // A refusal alone may be a role, a policy or Conditional Access: the tenant's Entra rows
                // become view-only only when the sign-in is also known to lack the write scope.
                if case .forbidden(let message) = error, request.roleKey.scope.kind == .entraDirectory,
                   let identity = identity(request.roleKey.identityId), !identity.signInMethod.isOwnApp,
                   await capabilities(identity: identity, tenantId: request.roleKey.tenantId).entraActivation == .unavailable,
                   var t = self.tenant(request.roleKey.tenantKey) {
                    t.entraActivation = .unsupported(reason: message)
                    state.upsertTenant(t)
                }
            }
        }
        for tenantKey in lostEligibility {
            Task { await self.refresh(tenantKey, interactive: false) }
        }
        for tenantKey in consentBlocked {
            guard var t = self.tenant(tenantKey) else { continue }
            t.discoveryMode = .manualRoles
            // Only an Entra app registration (Settings or pinned) can be consented to; the
            // first-party client ids are Microsoft's and are not ours to request consent for.
            let method = state.identities.first { $0.id == tenantKey.identityId }?.signInMethod ?? .ownApp
            t.lastDiscoveryError = method.isOwnApp
                ? "Activation not permitted in this tenant until an admin consents."
                : "Activation not permitted in this tenant for the \(method.displayName); try your own app registration instead."
            state.upsertTenant(t)
        }
        persist()
        noteTokenHint(outcomes)
        // "Active" is the service's own view; the access follows minutes later. The rows stay
        // marked as propagating until a probe says otherwise.
        watchPropagation(outcomes)
        let changedGroupTenants = Set(outcomes.compactMap { o -> TenantKey? in
            guard o.roleKey.scope.kind == .group, case .activated = o.result else { return nil }
            return o.roleKey.tenantKey
        })
        refreshRolesAfterGroupChange(changedGroupTenants)
        // The activation step shows its results first; it leaves select mode when it is closed.
        if selectionStep != .activate { selectMode = false }
        await rescheduleNotifications()
        // Runs independently so a slow policy fetch cannot hold the activation spinner; it only
        // updates cached policy/role data afterwards, never `inFlight`.
        Task { await self.learnPoliciesForManualRoles(outcomes) }
        return outcomes
    }

    // MARK: Stale token hint

    /// The account the panel's stale-token hint names, or nil when there is none.
    var tokenHint: (identityId: String, account: String)? {
        guard let id = tokenHintAccounts.first else { return nil }
        return (id, identity(id)?.upn ?? id)
    }

    /// Raises the hint for each account the outcomes affect, unless it was dismissed for that account.
    func noteTokenHint(_ outcomes: [ActivationOutcome]) {
        for id in TokenCacheHint.affectedAccounts(outcomes, method: { identity($0)?.signInMethod })
        where !settings.dismissedTokenHintAccounts.contains(id) && !tokenHintAccounts.contains(id) {
            tokenHintAccounts.append(id)
        }
    }

    /// Hides the hint for the account it names and remembers not to raise it again for that account.
    func dismissTokenHint() {
        guard let hint = tokenHint else { return }
        tokenHintAccounts.removeAll { $0 == hint.identityId }
        settings.dismissedTokenHintAccounts.insert(hint.identityId)
    }

    // MARK: Quick activate

    /// Option-click path. Returns false when the dialog is needed; the caller opens it.
    /// Nothing opens a dialog while offline or while the same role is already being activated:
    /// returning true says the click was handled.
    func quickActivate(_ key: RoleKey) async -> Bool {
        guard isOnline, !inFlight.contains(key) else { return true }
        // No shortcut extends: a role with access or an open request goes to its form.
        guard activationSkipReason(key) == nil, let role = role(for: key) else { return false }
        guard case .ready(let requests) = QuickActivate.decide(role: role, memory: remembered(for: key), minimumJustification: managed.minimumJustificationLength) else { return false }
        let outcomes = await activate(requests)
        await notifyOutcome(title: role.displayName, outcomes: outcomes, attempted: requests.count)
        return true
    }

    func quickRun(profileId: UUID) async -> Bool {
        guard isOnline else { return true }
        guard let profile = profile(id: profileId) else { return false }
        let items = plan(for: profileId)
        // A tenant that was never read (its account needs a sign-in) plans as not eligible. The dialog
        // has to show that; a shortcut must not quietly run the rest of the profile.
        guard !items.contains(where: { $0.role == nil && roles[$0.roleKey.tenantKey] == nil }) else { return false }
        guard case .ready(let requests) = QuickActivate.decide(items: items, justification: profile.lastJustification, minimumJustification: managed.minimumJustificationLength) else { return false }
        guard !requests.contains(where: { inFlight.contains($0.roleKey) }) else { return true }
        let outcomes = await runProfile(id: profileId, items: items, justification: requests.first?.justification ?? "", ticket: nil)
        await notifyOutcome(title: profile.name, outcomes: outcomes, attempted: requests.count)
        return true
    }

    /// Reports on the outcomes the activation returned rather than on `progress`, which a later
    /// refresh may already have cleared or moved onto a rekeyed role. `attempted` is the number of
    /// requests the run set out to make, so an empty outcome list can be told apart from having had
    /// nothing to do at all.
    func notifyOutcome(title: String, outcomes: [ActivationOutcome], attempted: Int) async {
        await notifier.notify(title: title,
                              body: ActivationSummary.body(outcomes: outcomes, attempted: attempted,
                                                           names: summaryName(for:)))
    }

    // MARK: Activation helpers

    /// Moves a manual role from the key the user typed to the key the provider resolved it to.
    /// The row keeps `source: .manual` and its detail; `ManualRoleSource.merge` drops it once
    /// discovery returns the same scope and name.
    private func rekey(from old: RoleKey, to new: RoleKey) {
        let tenantKey = old.tenantKey
        guard tenantKey == new.tenantKey else { return }
        if let i = state.manualRoles.firstIndex(where: { $0.tenantKey == tenantKey && $0.scope == old.scope }) {
            state.manualRoles[i].scope = new.scope
        }
        if let remembered = state.memory(for: old) {
            state.memory.removeAll { $0.roleKey == old }
            state.remember(roleKey: new, justification: remembered.justification, duration: remembered.lastDuration)
        }
        if let i = roles[tenantKey]?.firstIndex(where: { $0.key == old }), let row = roles[tenantKey]?[i] {
            roles[tenantKey]?[i] = EligibleRole(key: new, displayName: row.displayName, detail: row.detail,
                                                source: row.source, policy: row.policy, isPrivileged: row.isPrivileged)
        }
        if let policy = policyCache[old] { policyCache[old] = nil; policyCache[new] = policy }
        if let p = progress[old] { progress[old] = nil; progress[new] = p }
        active[old] = nil
        for i in state.profiles.indices {
            for j in state.profiles[i].entries.indices where state.profiles[i].entries[j].roleKey == old {
                state.profiles[i].entries[j].roleKey = new
            }
        }
    }

    /// A manual role has no policy until Entra accepts an activation; that is the moment we can read one.
    private func learnPoliciesForManualRoles(_ outcomes: [ActivationOutcome]) async {
        let generation = configGeneration
        for outcome in outcomes {
            guard case .activated = outcome.result,
                  let role = self.role(for: outcome.roleKey), role.source == .manual,
                  let identity = self.identity(outcome.roleKey.identityId),
                  let provider = coordinator.provider(for: outcome.roleKey.scope.kind),
                  let policy = try? await provider.policy(for: role, identity: identity) else { continue }
            guard generation == configGeneration else { return }
            policyCache[outcome.roleKey] = policy
            let tenantKey = outcome.roleKey.tenantKey
            guard let index = roles[tenantKey]?.firstIndex(where: { $0.key == outcome.roleKey }) else { continue }
            roles[tenantKey]?[index].policy = policy
        }
    }

    // MARK: Deactivation

    static let scheduleStarted = "This activation has already started, so there is no schedule left to cancel. Nothing was ended."
    static let scheduleTooClose = "The schedule could not be canceled and starts within a minute, so nothing else was tried. Check it again once it starts."
    /// A fallback deactivation is sent only this far ahead of the start, so it can never land after it.
    static let scheduleMargin: TimeInterval = 60

    /// Withdraws exactly this request, and only while it still waits for an approver.
    func cancelPending(_ id: AssignmentID) async {
        guard let a = active.instance(id), a.status == .pendingApproval else { return }
        await withdraw(a, done: "Request withdrawn") { identity in
            if let live = try await self.readAgain(a, identity: identity), live.status != .pendingApproval { return Self.noLongerPending }
            try await self.coordinator.cancelPendingRequest(a, identity: identity)
            return nil
        }
    }

    /// Cancels exactly this schedule, and only before it starts: once access is in effect the same
    /// call would end it, which nobody asked for.
    func cancelSchedule(_ id: AssignmentID) async {
        guard let a = active.instance(id), a.status == .scheduled else { return }
        func started(_ live: ActiveAssignment) -> Bool { live.status != .scheduled || live.startDateTime <= .now }
        await withdraw(a, done: "Schedule canceled") { identity in
            if started(a) { return Self.scheduleStarted }
            if let live = try await self.readAgain(a, identity: identity), started(live) { return Self.scheduleStarted }
            do {
                try await self.coordinator.cancelPendingRequest(a, identity: identity)
            } catch {
                // Providers differ on whether cancel is accepted once the schedule exists, so a
                // deactivation is tried instead, but only on a schedule just seen still waiting and
                // well before its start. A network failure may have delivered the cancel: no fallback.
                if case PIMError.network = error { throw error }
                guard let live = try await self.readAgain(a, identity: identity) else { throw error }
                if started(live) { return Self.scheduleStarted }
                guard live.startDateTime > .now.addingTimeInterval(Self.scheduleMargin) else { return Self.scheduleTooClose }
                try await self.coordinator.deactivate(live, identity: identity)
            }
            return nil
        }
    }

    /// The same assignment as the service has it now; nil when it lists none. The service can lag
    /// behind a request sent a moment ago, so nil alone does not mean the request is gone.
    private func readAgain(_ a: ActiveAssignment, identity: Identity) async throws -> ActiveAssignment? {
        guard let provider = coordinator.provider(for: a.roleKey.scope.kind), let tenant = self.tenant(a.roleKey.tenantKey) else { return nil }
        return try await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: tenant.tenantId, scopes: provider.scopes) { @Sendable in
            try await provider.activeAssignments(identity: identity, tenant: tenant)
        }.first { $0.isSameInstance(as: a) }
    }

    /// Runs `send`, which returns why it sent nothing when the request turned out to be settled.
    private func withdraw(_ a: ActiveAssignment, done: String, _ send: (Identity) async throws -> String?) async {
        let key = a.roleKey
        guard !inFlight.contains(key), let identity = self.identity(key.identityId) else { return }
        guard isOnline else { requestErrors[a.id] = "Offline. Reconnect to make changes."; return }
        let generation = configGeneration
        requestErrors[a.id] = nil
        accessOutcome = nil
        inFlight.insert(key)
        defer { inFlight.remove(key) }
        do {
            let settled = try await send(identity)
            guard generation == configGeneration else { return }
            if settled == nil { active.remove(a.id) }
            if active[key] == nil { stopWatchingPropagation(key) }
            accessOutcome = settled ?? done
            await rescheduleNotifications()
        } catch {
            guard generation == configGeneration else { return }
            let message = Self.message(error)
            requestErrors[a.id] = message
            logError("\(summaryName(for: key)): \(message)")
        }
        // The list, the role's row and the counts all follow what the service says next.
        refreshWhenIdle(key.tenantKey, kinds: [key.scope.kind])
    }

    /// Why this assignment's Deactivate is withheld: the service is told which schedule to end,
    /// and without one it could end a sibling instead. Nil when the target is exact.
    func deactivationUnavailableReason(_ a: ActiveAssignment) -> String? {
        active.isAmbiguous(a) ? Self.ambiguousDeactivation : nil
    }

    static let ambiguousDeactivation = "This role has more than one active assignment here and the service does not say which is which. Deactivate it in the portal."

    /// The entitlement's one assignment. With several instances the caller must name one.
    @discardableResult
    func deactivate(_ key: RoleKey) async -> DeactivationPhase {
        let all = active.instances(for: key)
        guard all.count <= 1 else {
            deactivationTargets[key] = nil
            deactivationProgress[key] = .blocked(Self.ambiguousDeactivation)
            return .blocked(Self.ambiguousDeactivation)
        }
        return await deactivate(AssignmentID(roleKey: key, instance: all.first?.id.instance ?? ""))
    }

    /// Ends exactly this active instance: account, tenant, scope and the provider's own identifier.
    /// A schedule is not access yet; `cancelSchedule` takes that one.
    @discardableResult
    func deactivate(_ id: AssignmentID) async -> DeactivationPhase {
        let key = id.roleKey
        guard !inFlight.contains(key) else { return .blocked("A request is already in progress") }
        func blocked(_ message: String) -> DeactivationPhase {
            let result = DeactivationPhase.blocked(message)
            deactivationTargets[key] = id
            deactivationProgress[key] = result
            return result
        }
        guard isOnline else { return blocked("Connect to the internet to deactivate this role") }
        guard canActivate(key) else { return blocked(entraViewOnlyReason(for: key.tenantKey) ?? "This role is view-only") }
        // Looked up again by identity: a refresh since the click may have replaced or removed it.
        guard let a = active.instance(id), let identity = self.identity(key.identityId) else {
            return blocked(active.instances(for: key).contains { $0.id == id } ? Self.ambiguousDeactivation : "This role is no longer active")
        }
        guard !active.isAmbiguous(a) else { return blocked(Self.ambiguousDeactivation) }
        deactivationTargets[key] = id
        guard a.status == .active else { return blocked("This assignment cannot be deactivated yet") }
        let remaining = 300 - Date.now.timeIntervalSince(a.startDateTime)
        if remaining > 0 { return blocked("Can be deactivated in \(Int(remaining.rounded(.up))) s (minimum active duration)") }
        deactivationProgress[key] = .working
        let generation = configGeneration
        inFlight.insert(key)
        defer { inFlight.remove(key) }
        do {
            try await coordinator.deactivate(a, identity: identity)
            guard generation == configGeneration else { return .blocked("Configuration changed during deactivation") }
            active.remove(a.id)
            deactivated[key] = (a, .now)
            if active[key] == nil { stopWatchingPropagation(key) }
            deactivationProgress[key] = .succeeded
            retainDeactivatedRow(a)
            if key.scope.kind == .group { refreshRolesAfterGroupChange([key.tenantKey]) }
            await rescheduleNotifications()
            return .succeeded
        } catch {
            guard generation == configGeneration else { return .blocked("Configuration changed during deactivation") }
            let message = (error as? PIMError)?.userMessage ?? error.localizedDescription
            let result: DeactivationPhase
            if case .policyViolation = error as? PIMError { result = .blocked(message) }
            else { result = .failed(message) }
            deactivationProgress[key] = result
            tenantErrors[key.tenantKey] = message
            logError("\(summaryName(for: key)): \(message)")
            return result
        }
    }

    /// Membership changes carry roles with them; give the directory a moment, then re-read roles only.
    private func refreshRolesAfterGroupChange(_ tenantKeys: Set<TenantKey>) {
        guard !tenantKeys.isEmpty else { return }
        let generation = configGeneration
        Task {
            try? await Task.sleep(for: .seconds(5))
            guard generation == self.configGeneration else { return }
            // A refresh already in flight would make `refresh` return without re-reading; wait it out once.
            if tenantKeys.contains(where: { self.busy.contains($0) }) {
                try? await Task.sleep(for: .seconds(5))
                guard generation == self.configGeneration else { return }
            }
            for key in tenantKeys where self.tenant(key) != nil {
                await self.refresh(key, kinds: [.entraDirectory, .azureResource])
            }
        }
    }

    func clearProgress(_ keys: [RoleKey]) { for k in keys { progress[k] = nil } }
}

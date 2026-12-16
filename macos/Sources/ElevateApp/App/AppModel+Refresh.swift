import Foundation
import ElevateCore

@MainActor
extension AppModel {
    // MARK: Refresh

    /// Called when the menu bar panel opens. Runs in its own task so closing the panel cannot cancel it.
    func panelOpened() {
        panelIsOpen = true
        guard resetPhase == nil else { return }
        // A stale filter must never survive a reopen: the panel always opens showing everything.
        // The one exception is a return from reviewing a request, which comes back to its list.
        // So does a request's review page, with its draft: the panel closes on its own when it loses focus.
        let returning = keepsAccessView || (panelSelection == .allTenants && reviewingRequest != nil && accessView == .review)
        keepsAccessView = false
        if !returning {
            searchQuery = ""
            showActiveOverview = false
            accessView = .active
            accessScope = nil
            accessOutcome = nil
            lastReviewed = nil
            reviewAnchor = nil
            closeRequestReview()
        }
        confirmingRequest = nil
        requestErrors = [:]
        highlightedRole = nil
        // Nor an old deactivation outcome: "Connect to the internet…" means nothing an hour later.
        deactivationProgress = deactivationProgress.filter { $0.value == .working }
        panelIsOpen = true
        browsing = false
        // A "Sign out …?" card or the all-profiles popover must not be waiting when the panel comes back.
        signOutRequest = nil
        allProfilesOpen = false
        forgetVanishedProfiles()
        reopenProfileSelection()
        var trackersChanged = false
        for tenant in state.tenants {
            var tracker = state.roleTracker(tenant.id)
            let before = tracker
            tracker.panelOpened()
            if tracker != before {
                state.setRoleTracker(tenant.id, tracker)
                trackersChanged = true
            }
        }
        // A panel open before `bootstrap()` finishes loading state must not write a default
        // state over the saved file; and there is nothing to persist when nothing changed.
        if trackersChanged, bootstrapped { persist() }
        guard bootstrapped, isOnline, !identities.isEmpty else { return }
        Task { await self.pollAccessPackagesIfDue() }
        guard Date().timeIntervalSince(lastRefresh) > 30 else { return }
        Task { await self.refreshAll() }
    }

    /// `userInitiated` (the Refresh button) may prompt for sign-in; every other caller — the
    /// timer, wake, launch, the network coming back, a panel open — is silent, so no browser or
    /// auth sheet ever appears without the user having asked for it.
    /// `only` limits the refresh to one tenant (Refresh on a tenant view), leaving the others and the refresh timer alone.
    func refreshAll(userInitiated: Bool = false, only: TenantKey? = nil) async {
        if userInitiated {
            if let only { declinedTenants.remove(only) } else { declinedTenants.removeAll() }
            // Consent granted since the refusal is only noticed by asking again; a read that is still refused latches again.
            for var tenant in state.tenants where tenant.groupsUnavailableReason != nil && (only == nil || tenant.id == only) {
                tenant.groupsUnavailableReason = nil
                state.upsertTenant(tenant)
            }
        }
        if only == nil { lastRefresh = .now }
        let generation = discoveryGeneration
        let keys = state.tenants.map(\.id).filter { only == nil || $0 == only }
        await withTaskGroup(of: Void.self) { group in
            for key in keys {
                group.addTask {
                    guard await self.discoveryGeneration == generation else { return }
                    await self.refresh(key, interactive: userInitiated)
                }
            }
        }
        guard generation == discoveryGeneration else { return }
        pruneSeenApprovals()
    }

    /// `interactive` allows one sign-in prompt per tenant per session when silent acquisition
    /// fails; the default suits callers acting on a user gesture. Background callers pass false:
    /// a tenant that then needs a sign-in keeps its known rows and joins `tenantsAwaitingSignIn`.
    func refresh(_ key: TenantKey, kinds requestedKinds: Set<RoleScopeKind>? = nil, interactive: Bool = true) async {
        let generation = discoveryGeneration
        guard let identity = self.identity(key.identityId), let tenant = self.tenant(key) else { return }
        // An account without a saved sign-in would only prompt on every refresh; it waits for "Sign in again".
        guard !signInNeeded.contains(identity.id) else { return }
        guard !busy.contains(key) else { return }
        busy.insert(key)
        defer { busy.remove(key); replanUnloadedRows(key); pruneActivationSessions(reportingFailures: true) }
        // The read races a deadline: a call that never returns (a sign-in nobody answers, a list that
        // never ends) would otherwise leave the tenant busy, and every later refresh a no-op, for good.
        // A stream, not a task group: a group would still wait for the read it gave up on.
        let (outcome, finish) = AsyncStream.makeStream(of: Bool.self)
        let work = Task {
            await self.refreshCore(key, identity: identity, tenant: tenant, kinds: requestedKinds, interactive: interactive, generation: generation)
            finish.yield(false)
        }
        let deadline = refreshDeadline
        // Only a read that got nowhere for a whole deadline is stuck: a large tenant's first load
        // can take longer than that and still be reading.
        let timer = Task {
            var seen = self.refreshProgress[key]
            while (try? await Task.sleep(for: deadline)) != nil {
                let now = self.refreshProgress[key]
                if now == seen { finish.yield(true); return }
                seen = now
            }
        }
        var outcomes = outcome.makeAsyncIterator()
        let timedOut = await outcomes.next() ?? false
        timer.cancel()
        // Also when the caller itself was cancelled: the read is no longer its child.
        if timedOut || Task.isCancelled { work.cancel() }
        guard timedOut, generation == discoveryGeneration, self.tenant(key) != nil else { return }
        let message = "Refresh timed out: nothing was read for \(Countdown.label(deadline)). Try again."
        tenantErrors[key] = message
        for source in sources.keys where source.tenant == key { sources[source]?.problem = .failed(message) }
        logError("\(tenant.displayName): \(message)")
    }

    private func refreshCore(_ key: TenantKey, identity: Identity, tenant initial: TenantContext, kinds requestedKinds: Set<RoleScopeKind>?,
                             interactive: Bool, generation: Int) async {
        var tenant = initial
        // The logo is read again only when the user asked (adding a tenant, Refresh), not on every timer tick.
        // A failed read keeps the logo already known.
        if interactive, requestedKinds == nil {
            do {
                let logos = try await discovery.tenantLogos(tenantId: key.tenantId)
                guard generation == configGeneration, self.tenant(key) != nil else { return }
                if tenant.logoURL != logos.light || tenant.darkLogoURL != logos.dark {
                    tenant.logoURL = logos.light
                    tenant.darkLogoURL = logos.dark
                    state.upsertTenant(tenant)
                    persist()
                }
            } catch {}
        }
        // A kinds-restricted refresh re-reads only some providers, so it must not clear errors it cannot re-earn.
        if requestedKinds == nil { tenantErrors[key] = nil }

        // Set when a silent read needed a sign-in this pass; decides the tenant's flag at the end.
        var awaitingSignIn = false
        // Runs a provider read; prompts at most once per tenant per session, never for a tenant that was removed meanwhile.
        func acquire<T: Sendable>(_ scopes: [String], _ op: @Sendable @escaping () async throws -> T) async throws -> T {
            guard self.tenant(key) != nil else { throw CancellationError() }
            if !interactive {
                do {
                    return try await op()
                } catch PIMError.interactionRequired, PIMError.claimsChallenge {
                    awaitingSignIn = true
                    throw PIMError.interactionRequired
                }
            }
            if declinedTenants.contains(key) { return try await op() }
            do {
                return try await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: key.tenantId, scopes: scopes, operation: op)
            } catch let e as PIMError where Self.isDeclinedSignIn(e) {
                guard self.tenant(key) != nil else { throw CancellationError() }
                declinedTenants.insert(key)
                throw PIMError.signInDeclined
            }
        }

        // A tenant with no Azure at all is not worth a request per refresh; the breaker is cleared by Retry discovery.
        // A first-party sign-in (Azure CLI / PowerShell) is not known to hold any Graph PIM scope, so
        // its Graph providers are read only where the token service reported one; otherwise they are
        // skipped and the account stays Azure-only.
        // Every kind this identity can read at all, before any per-refresh restriction.
        var eligibleKinds: [RoleScopeKind] = tenant.azureUnavailableReason == nil ? [.entraDirectory, .azureResource, .group, .appRole] : [.entraDirectory, .group, .appRole]
        if !identity.signInMethod.isPreauthorisedForEntraActivation {
            let reported = await capabilities(identity: identity, tenantId: key.tenantId)
            guard generation == discoveryGeneration, self.tenant(key) != nil else { return }
            // No evidence this time (offline, a sign-in needed) keeps the last answer instead of dropping rows.
            let known = reported == .unknown ? signInCapabilities[key] ?? .unknown : reported
            signInCapabilities[key] = known
            if known.entraRead != .available { eligibleKinds.removeAll { $0 == .entraDirectory } }
            if known.groups != .available { eligibleKinds.removeAll { $0 == .group || $0 == .appRole } }
        }
        // App roles are read with the group permissions, so a tenant that refused those has neither.
        if tenant.groupsUnavailableReason != nil { eligibleKinds.removeAll { $0 == .group || $0 == .appRole } }
        // A kinds-restricted refresh reads only these providers.
        var kinds = eligibleKinds
        if let requestedKinds { kinds.removeAll { !requestedKinds.contains($0) } }
        let providers: [any PIMProvider] = kinds.compactMap { coordinator.provider(for: $0) }
        // Start from what we already know so a transient failure never blanks a provider's rows, and so a
        // kinds-restricted refresh keeps the rows of the kinds it does not re-read. Kinds this identity
        // cannot read at all (a first-party account's Entra rows, a consent-refused tenant's groups) still drop.
        var discoveredByKind: [RoleScopeKind: [EligibleRole]] = Dictionary(grouping: roles(for: key).filter { $0.source == .discovered && eligibleKinds.contains($0.key.scope.kind) }) { $0.key.scope.kind }
        var errors: [String] = []
        // The same failures by source, so the view can name them and retry one.
        var failedKinds: [RoleScopeKind: String] = [:]
        var consentBlocked = tenant.discoveryMode != .automatic
        var kindsWithActive: Set<RoleScopeKind> = []
        var current: [ActiveAssignment] = []
        var azureOff = false
        // Told apart from `kindsWithActive`, which a refused group read joins only to drop its rows.
        var readAssignments: Set<RoleScopeKind> = []
        var failedAssignments: [RoleScopeKind: any Error] = [:]

        for provider in providers {
            let kind = provider.kind
            let isEntra = kind == .entraDirectory
            let isAzure = kind == .azureResource
            let isGroup = kind == .group
            let tenantSnapshot = tenant
            // Eligible roles. Entra honours the consent block; ARM consent is user-consentable.
            if !(isEntra && consentBlocked) {
                do {
                    let found = try await acquire(provider.scopes) { @Sendable in
                        try await provider.eligibleRoles(identity: identity, tenant: tenantSnapshot)
                    }
                    refreshProgress[key, default: 0] += 1
                    let withPolicies = await applyPolicies(to: found, identity: identity)
                    guard generation == discoveryGeneration else { return }
                    discoveredByKind[kind] = withPolicies
                    if kind == .appRole { appRolesRefused.remove(key) }
                    if isEntra, let support = await probeEntraActivation(identity: identity, tenantId: key.tenantId),
                       support != tenant.entraActivation {
                        guard generation == discoveryGeneration, self.tenant(key) != nil else { return }
                        tenant.entraActivation = support
                        state.upsertTenant(tenant)
                        persist()
                    }
                    if isEntra, let available = await probeAccessPackages(identity: identity, tenantId: key.tenantId),
                       available != tenant.accessPackagesAvailable {
                        guard generation == discoveryGeneration, self.tenant(key) != nil else { return }
                        tenant.accessPackagesAvailable = available
                        state.upsertTenant(tenant)
                        persist()
                    }
                } catch PIMError.consentRequired where isEntra {
                    guard generation == discoveryGeneration else { return }
                    discoveredByKind[kind] = []
                    consentBlocked = true
                    tenant.discoveryMode = .manualRoles
                    tenant.lastDiscoveryError = "Role discovery not permitted in this tenant. Configure known roles or ask an admin to consent."
                    state.upsertTenant(tenant)
                    persist()
                } catch let error as PIMError where isGroup && Self.isGroupConsentFailure(error) {
                    guard generation == discoveryGeneration, self.tenant(key) != nil else { return }
                    discoveredByKind[kind] = []
                    latchGroupsOff(&tenant, error, ownApp: identity.signInMethod.isOwnApp)
                    // Claim the kind so the tail filter drops group rows we read before consent was refused.
                    kindsWithActive.insert(kind)
                    continue   // skip the active read for this provider
                } catch PIMError.forbidden where kind == .appRole {
                    // Not a refresh failure: a tenant without the preview answers this way every time.
                    guard generation == discoveryGeneration else { return }
                    discoveredByKind[kind] = []
                    appRolesRefused.insert(key)
                } catch is CancellationError {
                    return
                } catch PIMError.signInDeclined, PIMError.interactionRequired {
                    // A silent refresh that needs a sign-in is not a failure; the flag says so.
                    if interactive, !errors.contains(PIMError.signInDeclined.userMessage) { errors.append(PIMError.signInDeclined.userMessage) }
                } catch let error as PIMError where isAzure && Self.azureUnavailableReason(for: error) != nil {
                    guard generation == discoveryGeneration else { return }
                    azureOff = true
                    tenant.azureUnavailableReason = Self.azureUnavailableReason(for: error)
                    state.upsertTenant(tenant)
                    persist()
                } catch {
                    let reason = (error as? PIMError)?.userMessage ?? error.localizedDescription
                    failedKinds[kind] = reason
                    errors.append("\(Self.label(kind)): \(reason)")
                }
            }
            // Active assignments. Whatever Azure rows we already know stay as they are.
            if isAzure && azureOff { continue }
            do {
                let snapshot = tenant
                let found: [ActiveAssignment]
                if isEntra && consentBlocked {
                    found = try await provider.activeAssignments(identity: identity, tenant: snapshot)
                } else {
                    found = try await acquire(provider.scopes) { @Sendable in
                        try await provider.activeAssignments(identity: identity, tenant: snapshot)
                    }
                }
                guard generation == discoveryGeneration else { return }
                refreshProgress[key, default: 0] += 1
                current += found
                kindsWithActive.insert(kind)
                readAssignments.insert(kind)
            } catch PIMError.interactionRequired where isEntra && consentBlocked {
                failedAssignments[kind] = PIMError.consentRequired
            } catch PIMError.consentRequired where isEntra && consentBlocked {
                failedAssignments[kind] = PIMError.consentRequired
            } catch let error as PIMError where error == .signInDeclined || error == .interactionRequired {
                failedAssignments[kind] = error
                if interactive, !errors.contains(PIMError.signInDeclined.userMessage) { errors.append(PIMError.signInDeclined.userMessage) }
            } catch is CancellationError {
                return
            } catch let error as PIMError where isGroup && Self.isGroupConsentFailure(error) {
                guard generation == discoveryGeneration, self.tenant(key) != nil else { return }
                latchGroupsOff(&tenant, error, ownApp: identity.signInMethod.isOwnApp)
                // Claim the kind so the tail filter drops any group rows read before consent was refused.
                kindsWithActive.insert(kind)
            } catch let error as PIMError where isAzure && Self.azureUnavailableReason(for: error) != nil {
                guard generation == discoveryGeneration else { return }
                azureOff = true
                tenant.azureUnavailableReason = Self.azureUnavailableReason(for: error)
                state.upsertTenant(tenant)
                persist()
            } catch {
                failedAssignments[kind] = error
                let reason = (error as? PIMError)?.userMessage ?? error.localizedDescription
                failedKinds[kind] = failedKinds[kind] ?? reason
                errors.append("\(Self.label(kind)): \(reason)")
            }
        }

        // Approvals are opportunistic: a 403, a missing consent or a network failure leaves the
        // previous list for that tenant and kind untouched. To review says so beside that list; it
        // is not a failure of the refresh.
        // `kinds` already excludes Entra and groups for a first-party sign-in, so those accounts
        // read only the Azure approvals.
        var readApprovals: [RoleScopeKind: [ApprovalRequest]] = [:]
        var failedApprovals: [RoleScopeKind: any Error] = [:]
        let readsBefore = approvalReads
        for kind in kinds where !(kind == .azureResource && azureOff) && !(kind == .entraDirectory && consentBlocked) {
            guard let provider = approvalProviders[kind] else { continue }
            let snapshot = tenant
            do {
                readApprovals[kind] = try await acquire(provider.scopes) { @Sendable in
                    try await provider.pendingApprovals(identity: identity, tenant: snapshot)
                }
                refreshProgress[key, default: 0] += 1
            } catch {
                failedApprovals[kind] = error
            }
        }
        // Given up on: the approvals reads above swallow the cancellation, and a half-read must not land.
        guard generation == discoveryGeneration, !Task.isCancelled else { return }
        if self.tenant(key) != nil {
            for (kind, error) in failedAssignments { markFailed(AccessSource(tenant: key, kind: kind, list: .mine), error) }
            for (kind, error) in failedApprovals { markFailed(AccessSource(tenant: key, kind: kind, list: .review), error) }
            for (kind, list) in readApprovals {
                let source = AccessSource(tenant: key, kind: kind, list: .review)
                // A decision replaced this list while it was being read: the newer one stands.
                guard approvalReads[source] == readsBefore[source] else { continue }
                storeApprovals(list, from: source)
            }
            // Kinds this sign-in can no longer read keep their last list, which can no longer be trusted.
            if requestedKinds == nil {
                for kind in (approvals[key] ?? [:]).keys where readApprovals[kind] == nil && failedApprovals[kind] == nil {
                    markFailed(AccessSource(tenant: key, kind: kind, list: .review), PIMError.consentRequired)
                }
            }
            if !readApprovals.isEmpty { await announceNewApprovals() }
        }

        guard generation == discoveryGeneration else { return }
        let manual = ManualRoleSource.eligibleRoles(from: state.manualRoles, tenantKey: key).map { role -> EligibleRole in
            var r = role
            if let policy = policyCache[r.key] { r.policy = policy }
            return r
        }
        let discovered = discoveredByKind.values.flatMap { $0 }.sorted { $0.displayName < $1.displayName }
        roles[key] = ManualRoleSource.merge(discovered: discovered, manual: manual)
        // Only a full, error-free discovery may move the new-role baseline: a partial or failed
        // read would otherwise report the missing kinds as new when they come back.
        if requestedKinds == nil, errors.isEmpty, !consentBlocked {
            await observeDiscoveredRoles(key, discovered: discovered)
        } else if self.tenant(key) != nil {
            // Still stamps roles seen for the first time, but drops nothing: every key already
            // recorded for this tenant is in the set.
            let before = state.roleUsage
            let recorded = state.roleUsage.entries.map(\.roleKey).filter { $0.tenantKey == key }
            state.roleUsage.observe(tenant: key, discovered: Set(roles(for: key).map(\.key) + recorded), now: usageNow())
            if state.roleUsage != before { persist() }
        }
        // Replace only the kinds we successfully re-read; keep the rest.
        active.removeAll { $0.roleKey.tenantKey == key && kindsWithActive.contains($0.roleKey.scope.kind) }
        // Every instance is kept; a second representation of one instance replaces the first.
        for a in current where !Self.isStaleRead(a, deactivated: deactivated[a.roleKey]) { active.upsert(a) }
        for kind in readAssignments { markRead(AccessSource(tenant: key, kind: kind, list: .mine)) }
        if errors.isEmpty { latchScopeDefaults(key) }
        // Seen active, e.g. activated in the portal: it is in use even though we did not activate it.
        // A day's precision is ample against the 90-day window, and keeps a refresh from rewriting the state every time.
        let before = state.roleUsage
        let stamp = usageNow()
        for a in current where a.status == .active {
            if let last = state.roleUsage.entry(a.roleKey)?.lastUsed, last >= stamp.addingTimeInterval(-86_400) { continue }
            state.roleUsage.markUsed(a.roleKey, direct: false, now: stamp)
        }
        if state.roleUsage != before { persist() }
        if !errors.isEmpty {
            let message = errors.joined(separator: " · ")
            tenantErrors[key] = message
            logError("\(tenant.displayName): \(message)")
        }
        if self.tenant(key) != nil {
            // A restricted refresh answers only for the sources it read.
            var failures = requestedKinds == nil ? [:] : (readFailures[key] ?? [:]).filter { !kinds.contains($0.key) }
            failures.merge(failedKinds) { $1 }
            readFailures[key] = failures.isEmpty ? nil : failures
            rolesReadAt[key] = .now
            resolvePendingRoleAlert(key)
        }
        if awaitingSignIn { tenantsAwaitingSignIn.insert(key) } else { tenantsAwaitingSignIn.remove(key) }
        await rescheduleNotifications()
    }

    // MARK: Refresh helpers

    private static func isDeclinedSignIn(_ e: PIMError) -> Bool {
        switch e {
        case .interactionRequired: true
        case .network(let m): m.localizedCaseInsensitiveContains("cancel") || m.localizedCaseInsensitiveContains("timed out")
        default: false
        }
    }

    /// Latches PIM for Groups off for this tenant. Callers must already have checked
    /// `generation == discoveryGeneration` and that the tenant still exists.
    private func latchGroupsOff(_ tenant: inout TenantContext, _ error: PIMError, ownApp: Bool) {
        tenant.groupsUnavailableReason = Self.groupsOffReason(error, ownApp: ownApp)
        state.upsertTenant(tenant)
        persist()
    }

    /// A group read refused for permissions: the tenant has no PIM for Groups we can reach.
    /// A first-party or custom app without the group scopes answers 403 rather than a consent challenge.
    /// `GraphTransport.send` substitutes `.forbidden` for a 403 on non-own-app identities, so a missing
    /// group permission surfaces here as `.forbidden` rather than `.consentRequired`.
    /// Why groups are off. An app registration refused for anything but a missing permission scope
    /// gets Graph's own reason; consent would not help there.
    static func groupsOffReason(_ error: PIMError, ownApp: Bool) -> String {
        if ownApp, case .forbidden(let reason) = error { return "PIM for Groups is off in this tenant: \(reason)" }
        return "PIM for Groups is not permitted in this tenant until an admin consents to the group permissions."
    }

    private static func isGroupConsentFailure(_ error: PIMError) -> Bool {
        switch error {
        case .consentRequired, .forbidden: true
        default: false
        }
    }

    /// Spec §1: a tenant without Azure access shows no Azure rows and no error. These failures
    /// from an Azure *list* call mean "there is nothing here for this user", not "this refresh failed".
    private static func azureUnavailableReason(for error: PIMError) -> String? {
        switch error {
        case .policyViolation: "No Azure access in this tenant"
        case .interactionRequired, .consentRequired: "Azure sign-in was not completed"
        default: nil
        }
    }

    static func label(_ kind: RoleScopeKind) -> String {
        switch kind {
        case .entraDirectory: "Entra"
        case .azureResource: "Azure"
        case .group: "Groups"
        case .appRole: "App roles"
        }
    }

    /// Fills in policies, reusing the cache and fetching at most four at a time.
    /// A failed fetch keeps the cached policy when there is one, otherwise the manual default.
    private func applyPolicies(to roles: [EligibleRole], identity: Identity) async -> [EligibleRole] {
        let generation = discoveryGeneration
        var pending = roles.filter { policyCache[$0.key] == nil }
        // Pull the next role with an available provider, skipping any that have none.
        func nextRunnable() -> (EligibleRole, any PIMProvider)? {
            while let role = pending.popLast() {
                if let provider = coordinator.provider(for: role.key.scope.kind) { return (role, provider) }
            }
            return nil
        }
        let fetched = await withTaskGroup(of: (RoleKey, RolePolicy?).self) { group in
            for _ in 0..<4 {
                guard let (role, provider) = nextRunnable() else { break }
                group.addTask { (role.key, try? await provider.policy(for: role, identity: identity)) }
            }
            var out: [RoleKey: RolePolicy] = [:]
            for await (roleKey, policy) in group {
                if let policy { out[roleKey] = policy }
                self.refreshProgress[roleKey.tenantKey, default: 0] += 1
                if let (role, provider) = nextRunnable() {
                    group.addTask { (role.key, try? await provider.policy(for: role, identity: identity)) }
                }
            }
            return out
        }
        guard generation == discoveryGeneration else { return roles }
        for (roleKey, policy) in fetched { policyCache[roleKey] = policy }
        return roles.map { role in
            var r = role
            r.policy = policyCache[role.key] ?? .manualDefault
            return r
        }
        .sorted { $0.displayName < $1.displayName }
    }

    /// Feeds one tenant's discovered roles to its tracker; additions are announced once, named
    /// alphabetically, and marked in the panel until the second open.
    // internal for tests
    func observeDiscoveredRoles(_ key: TenantKey, discovered: [EligibleRole]) async {
        guard tenant(key) != nil else { return }
        var tracker = state.roleTracker(key)
        let added = tracker.observe(discovered: Set(discovered.map(\.key)))
        state.setRoleTracker(key, tracker)
        // Usage keeps manual roles too: the tenant's full list, not just what discovery returned.
        // An empty discovery stays empty, so the log drops nothing on it.
        let listed = discovered.isEmpty ? [] : discovered + roles(for: key)
        state.roleUsage.observe(tenant: key, discovered: Set(listed.map(\.key)), now: usageNow())
        persist()
        guard !added.isEmpty else { return }
        let names = discovered.filter { added.contains($0.key) }.map(\.displayName).sorted()
        let tenantName = tenant(key)?.displayName ?? key.tenantId
        await notifier.notify(title: "New roles available in \(tenantName)", body: names.joined(separator: ", "))
    }

    // MARK: Notifications

    // internal for AppModel (applyClientId) and AppModel+Activation
    func rescheduleNotifications() async {
        // Serialised, and the model is read only once the previous run is done: two interleaved runs
        // would let the older one add notifications for a role the newer one had just cleared.
        let previous = rescheduleTask
        let task = Task {
            await previous?.value
            guard !self.writesSuspended else { return }
            var names: [RoleKey: String] = [:]
            for list in self.roles.values { for r in list { names[r.key] = r.displayName } }
            var tenantNames: [TenantKey: String] = [:]
            for t in self.state.tenants { tenantNames[t.id] = t.displayName }
            await self.notifier.reschedule(assignments: Array(self.active.values), names: names, tenantNames: tenantNames)
        }
        rescheduleTask = task
        await task.value
    }
}

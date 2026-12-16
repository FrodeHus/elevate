import Foundation
import ServiceManagement
import ElevateCore

/// What Reset Elevate removes outside the storage directory. A seam, so tests never reach the real
/// keychain or login items.
struct RecoveryServices {
    /// Items of Elevate's keychain service, for every client id: how many there are, and remove them all.
    var savedSignInCount: @MainActor () throws -> Int
    var removeSavedSignIns: @MainActor () throws -> Void
    /// Whether Elevate registered itself as a login item, and undo that.
    var launchAtLoginRegistered: @MainActor () -> Bool
    var unregisterLaunchAtLogin: @MainActor () throws -> Void

    static var live: RecoveryServices {
        RecoveryServices(savedSignInCount: { try KeychainRefreshTokenStore.itemCount() },
                         removeSavedSignIns: { try KeychainRefreshTokenStore.removeAll() },
                         launchAtLoginRegistered: { [.enabled, .requiresApproval].contains(SMAppService.mainApp.status) },
                         unregisterLaunchAtLogin: { try SMAppService.mainApp.unregister() })
    }

    /// Nothing outside the app: what a model gets unless the production wiring says otherwise.
    static var none: RecoveryServices {
        RecoveryServices(savedSignInCount: { 0 }, removeSavedSignIns: {}, launchAtLoginRegistered: { false }, unregisterLaunchAtLogin: {})
    }
}

enum CacheClearState: Equatable {
    case clearing, cleared, refreshed, offline, failed

    var message: String? {
        switch self {
        case .clearing: nil
        case .cleared: "Cache cleared."
        case .refreshed: "Cache cleared. Roles and policies have been refreshed."
        case .offline: "Cache cleared. Reconnect to reload roles and policies."
        case .failed: "Couldn't clear all cached data."
        }
    }
}

struct ResetReview: Equatable {
    var inventory: ResetInventory
    /// The summary changed while it was open, so the last press did not count.
    var updated = false
}

enum ResetPhase: Equatable {
    /// `waiting`: a request already sent is being let finish first.
    case resetting(waiting: Bool)
    case incomplete(ResetReport)
    case finished
}

extension ResetStep {
    /// What the step removes, as the Reset incomplete page lists it; nil for the bookkeeping steps.
    var item: String? {
        switch self {
        case .credentials: "Saved sign-ins"
        case .notifications: "Expiry alerts"
        case .integrations: "Shortcut and launch at login"
        case .files: "Accounts, profiles, history and cached data"
        case .preferences: "Preferences and app registration settings"
        case .stopWork, .verify: nil
        }
    }
}

extension ResetProblem {
    var remedy: String? {
        switch self {
        case .keychainLocked: "Unlock your login keychain, then retry."
        case .notOwned: "Elevate couldn't confirm it owns some saved data, so it left it in place."
        case .markerUnwritable: "Elevate couldn't record its progress, so nothing was removed."
        case .failed: nil
        }
    }
}

@MainActor
extension AppModel {
    // MARK: Clear cache

    /// Drops what discovery read — roles, policies, approval lists — and reloads it with one silent
    /// refresh. Accounts, tenants, configured roles, profiles, tracking, the published profile
    /// snapshot and every pending operation stay.
    func clearCache() async {
        guard cacheClear != .clearing, resetPhase == nil, !transferBusy else { return }
        cacheClear = .clearing
        // A refresh already under way would put back what it read before the clear.
        discoveryGeneration += 1
        writesSuspended = true
        var manual: [TenantKey: [EligibleRole]] = [:]
        for tenant in state.tenants {
            let rows = ManualRoleSource.eligibleRoles(from: state.manualRoles, tenantKey: tenant.id)
            if !rows.isEmpty { manual[tenant.id] = rows }
        }
        roles = manual
        policyCache = [:]
        rolesReadAt = [:]
        appRolesRefused = []
        approvals = [:]
        sources = [:]
        lastRefresh = .distantPast
        let problem = AppDataFiles.remove(AppDataFiles.rolesCache, in: store.directory)
        writesSuspended = false
        if problem != nil {
            cacheClear = .failed
            logError("Clear cache: the roles cache could not be removed")
            return
        }
        guard isOnline else { cacheClear = .offline; return }
        await refreshAll(userInitiated: false)
        // Only tenants that were read again count; one needing a sign-in keeps its own error.
        let readable = state.tenants.filter { !signInNeeded.contains($0.id.identityId) }
        let refreshed = !readable.isEmpty && readable.allSatisfy { rolesReadAt[$0.id] != nil && tenantErrors[$0.id] == nil }
        cacheClear = refreshed ? .refreshed : .cleared
    }

    // MARK: Reset review

    /// What a reset would remove now.
    var resetInventory: ResetInventory { ResetInventory(state: state, unreadable: stateUnreadable) }

    func openResetReview() {
        guard resetPhase == nil, cacheClear != .clearing, !transferBusy else { return }
        openSettings(.general)
        resetReview = ResetReview(inventory: resetInventory)
    }

    /// Back, Escape, Cancel: nothing changes.
    func cancelResetReview() {
        guard resetReview != nil else { return }
        resetReview = nil
        resetExportSaved = false
        focusResetLink = true
    }

    /// Keeps the open summary in step with the data under it.
    func refreshResetReview() {
        guard let review = resetReview, review.inventory != resetInventory else { return }
        resetReview = ResetReview(inventory: resetInventory, updated: true)
    }

    /// The review's Reset Elevate button. `shown` is the summary on screen when it was pressed: if
    /// the data changed since, the summary is refreshed and nothing runs until the next press.
    func confirmReset(shown: ResetInventory) {
        guard resetPhase == nil, resetReview != nil, !transferBusy else { return }
        guard shown == resetInventory else {
            resetReview = ResetReview(inventory: resetInventory, updated: true)
            return
        }
        resetReview = nil
        resetPhase = .resetting(waiting: false)
        Task { await runReset() }
    }

    func retryReset() {
        guard case .incomplete = resetPhase else { return }
        resetPhase = .resetting(waiting: false)
        Task { await runReset() }
    }

    // MARK: Reset

    /// Runs, or resumes, every unfinished step. Nothing here signs out remotely or changes anything
    /// in the cloud: active roles and pending requests stay as they are.
    func runReset() async {
        resetPhase = .resetting(waiting: false)
        writesSuspended = true
        configGeneration += 1
        discoveryGeneration += 1
        store.writes.close()
        let report = await ResetRun.run(in: store.directory, perform: { await self.performResetStep($0) },
                                        verify: { await self.verifyReset() })
        if report.succeeded {
            resetPhase = .finished
            onResetComplete?()
        } else {
            resetPhase = .incomplete(report)
            for (step, problem) in report.problems { logError("Reset: \(step.rawValue) did not finish (\(problem))") }
            if let problem = report.markerProblem { logError("Reset: progress could not be recorded (\(problem))") }
        }
    }

    private func performResetStep(_ step: ResetStep) async -> ResetProblem? {
        switch step {
        case .stopWork:
            stopBackgroundWork()
            await waitForWorkInFlight()
            return nil
        case .credentials:
            return await removeCredentials()
        case .notifications:
            await notifier.removeAll()
            return nil
        case .integrations:
            hotKeys.unregister()
            hotKeys.onFire = nil
            guard recovery.launchAtLoginRegistered() else { return nil }
            do { try recovery.unregisterLaunchAtLogin() } catch { return .failed }
            return recovery.launchAtLoginRegistered() ? .failed : nil
        case .files:
            return AppDataFiles.remove(AppDataFiles.all, in: store.directory)
                ?? (AppDataFiles.remaining(AppDataFiles.all, in: store.directory).isEmpty ? nil : .failed)
        case .preferences:
            return settings.removeOwnedKeys().isEmpty ? nil : .failed
        case .verify:
            return nil   // `verifyReset` checks every step instead
        }
    }

    /// Checks again, from the source, that what each step removed is gone.
    private func verifyReset() async -> [ResetStep: ResetProblem] {
        var failures: [ResetStep: ResetProblem] = [:]
        if let problem = await savedSignInsRemaining() { failures[.credentials] = problem }
        if !AppDataFiles.remaining(AppDataFiles.all, in: store.directory).isEmpty { failures[.files] = .failed }
        // Removing again is harmless, and catches what a relaunch's settings wrote before resuming.
        if !settings.removeOwnedKeys().isEmpty || !settings.defaults.bool(forKey: AppSettings.legacyImportBlockedKey) {
            failures[.preferences] = .failed
        }
        if recovery.launchAtLoginRegistered() { failures[.integrations] = .failed }
        return failures
    }

    /// An activation, decision or sign-in already sent cannot be taken back: let it finish, but
    /// never replay it. Bounded, so a request that never answers cannot hold the reset forever.
    private func waitForWorkInFlight() async {
        let deadline = ContinuousClock.now + resetWaitLimit
        while hasWorkInFlight, ContinuousClock.now < deadline {
            resetPhase = .resetting(waiting: true)
            try? await Task.sleep(for: .milliseconds(100))
        }
        resetPhase = .resetting(waiting: false)
    }

    var hasWorkInFlight: Bool {
        signInsInFlight > 0 || !inFlight.isEmpty || !decisionInFlight.isEmpty
            || addAccountDraft?.working == true || runSessions.values.contains { $0.running }
    }

    /// Removes the saved sign-ins of every registration Elevate used: its keychain service, which
    /// holds the loopback tokens of every client id, and each registration's own MSAL cache. Local
    /// only: no sign-out page, no revocation, nothing of other apps or the CLI.
    private func removeCredentials() async -> ResetProblem? {
        var problem: ResetProblem?
        do { try recovery.removeSavedSignIns() } catch { problem = (error as? ResetKeychainError)?.problem ?? .failed }
        do {
            for provider in try await msalRegistrations() { try provider.removeAllCachedAccounts() }
        } catch {
            problem = problem ?? .failed
        }
        if let problem { return problem }
        return await savedSignInsRemaining()
    }

    /// Nil when no saved sign-in is left, otherwise why one is.
    private func savedSignInsRemaining() async -> ResetProblem? {
        do {
            if try recovery.savedSignInCount() > 0 { return .failed }
            for provider in try await msalRegistrations() where !(try await provider.identities()).isEmpty { return .failed }
            return nil
        } catch {
            return (error as? ResetKeychainError)?.problem ?? .failed
        }
    }

    /// The MSAL caches of a signed build: the Settings registration and every registration an
    /// account was added with, read from the saved state if this launch has not loaded it.
    private func msalRegistrations() async throws -> [MSALTokenProvider] {
        guard !ownAppViaLoopback else { return [] }
        let saved = stateLoaded ? state : ((try? await store.load()) ?? state)
        var ids = Set(saved.identities.compactMap { identity -> String? in
            if case .pinnedApp(let id) = identity.signInMethod { id } else { nil }
        })
        let typed = settings.pinnedClientId.trimmingCharacters(in: .whitespacesAndNewlines)
        if AppSettings.isValidClientId(typed) { ids.insert(typed) }
        guard let pinnedMSAL else { return msal.map { [$0] } ?? [] }
        return try (msal.map { [$0] } ?? []) + ids.sorted().map { try pinnedMSAL.provider(clientId: $0) }
    }
}

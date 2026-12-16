import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Stands in for the keychain service and the login item; nothing real is touched.
@MainActor
final class FakeRecovery {
    var signIns = 2
    var removeError: OSStatus?
    var loginItem = true

    var services: RecoveryServices {
        RecoveryServices(savedSignInCount: { self.signIns },
                         removeSavedSignIns: {
                             if let status = self.removeError { throw ResetKeychainError(status: status) }
                             self.signIns = 0
                         },
                         launchAtLoginRegistered: { self.loginItem },
                         unregisterLaunchAtLogin: { self.loginItem = false })
    }
}

actor ClosingNotifier: ExpiryNotifying {
    private(set) var removed = 0
    private(set) var scheduledAfterRemoval = 0
    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async {
        if removed > 0 { scheduledAfterRemoval += 1 }
    }
    func notify(title: String, body: String) async {}
    func setPackageExpiries(_ expiries: [PackageExpiry]) async {}
    func removeAll() async { removed += 1 }
}

@MainActor
struct AppModelDataRecoveryTests {
    private static func state() -> AppState {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        state.manualRoles = [ManualRole(tenantKey: Sample.tenantKey, scope: Sample.azureKey.scope, displayName: "Manual owner")]
        state.profiles = [ActivationProfile(name: "Fav", entries: [.init(roleKey: Sample.entraKey)], pinned: true)]
        return state
    }

    private static func tempDir() -> URL {
        let url = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("elevate-tests-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    private func file(_ model: AppModel, _ name: String) -> URL { model.store.directory.appendingPathComponent(name) }
    private func exists(_ model: AppModel, _ name: String) -> Bool { FileManager.default.fileExists(atPath: file(model, name).path) }

    /// Lets the unawaited state save land.
    private func settle() async { try? await Task.sleep(for: .milliseconds(50)) }

    private func waitForReset(_ model: AppModel) async {
        for _ in 0..<200 {
            if case .resetting = model.resetPhase { try? await Task.sleep(for: .milliseconds(10)) } else { return }
        }
    }

    // MARK: Review

    @Test func cancelPathsChangeNothing() async {
        let recovery = FakeRecovery()
        let model = await makeModel(state: Self.state(), recovery: recovery.services)
        defer { cleanup(model) }
        await settle()
        let before = try? Data(contentsOf: file(model, "state.json"))
        model.openResetReview()
        #expect(model.showingSettings && model.settingsSection == .general)
        #expect(model.resetReview?.inventory == ResetInventory(accounts: 1, trackedTenants: 1, favorites: 1))
        model.cancelResetReview()
        #expect(model.focusResetLink)
        model.openResetReview()
        #expect(model.handleEscape())          // Escape and Back
        model.openResetReview()
        model.openSettings(.accounts)          // leaving
        model.openResetReview()
        model.closeSettings()                  // Back to roles
        #expect(model.resetReview == nil)
        #expect(model.resetPhase == nil)
        #expect(recovery.signIns == 2 && recovery.loginItem)
        #expect(!ResetMarker.exists(in: model.store.directory))
        #expect((try? Data(contentsOf: file(model, "state.json"))) == before)
    }

    @Test func changedInventoryNeedsANewPressAndADoubleConfirmRunsOnce() async {
        let model = await makeModel(state: Self.state(), recovery: FakeRecovery().services)
        defer { cleanup(model) }
        var completions = 0
        model.onResetComplete = { completions += 1 }
        model.openResetReview()
        let shown = model.resetReview!.inventory
        model.state.identities.append(Sample.identity("id-2"))
        model.confirmReset(shown: shown)
        #expect(model.resetPhase == nil)
        #expect(model.resetReview?.updated == true)
        #expect(model.resetReview?.inventory.accounts == 2)

        let fresh = model.resetReview!.inventory
        model.confirmReset(shown: fresh)
        model.confirmReset(shown: fresh)
        await waitForReset(model)
        #expect(model.resetPhase == .finished)
        #expect(completions == 1)
    }

    @Test func unreadableStateGivesTheUncountedReview() async throws {
        let dir = Self.tempDir()
        try Data("{ broken".utf8).write(to: dir.appendingPathComponent("state.json"))
        let model = await makeModel(directory: dir)
        defer { cleanup(model) }
        #expect(model.notice == AppModel.unreadableStateNotice)
        model.openResetReview()
        #expect(model.resetReview?.inventory.unreadable == true)
        #expect(model.resetPhase == nil)   // never reset just because loading failed
        #expect(exists(model, "state.json.bak"))
    }

    // MARK: Clear cache

    private func readingModel(online: Bool) async -> (AppModel, StubHTTPClient, FakeTokenProvider) {
        let http = StubHTTPClient()
        await http.on("GET", "https://", body: Data(#"{"value":[]}"#.utf8))
        let tokens = FakeTokenProvider()
        let model = await makeModel(state: Self.state(), http: http, online: online, tokens: tokens)
        return (model, http, tokens)
    }

    @Test func clearOnlineDropsDiscoveryKeepsTheRestAndRefreshesSilently() async throws {
        let (model, http, tokens) = await readingModel(online: true)
        defer { cleanup(model) }
        try Data("{}".utf8).write(to: file(model, AppModel.managedProfilesCacheFile))
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Old discovered")]
        model.active[Sample.azureKey] = Sample.assignment(Sample.azureKey)
        let before = await http.requests.count
        await model.clearCache()
        #expect(model.cacheClear == .refreshed)
        #expect(await http.requests.count > before)
        #expect(await tokens.interactiveCalls.isEmpty)
        #expect(!model.roles(for: Sample.tenantKey).contains { $0.displayName == "Old discovered" })
        #expect(model.roles(for: Sample.tenantKey).contains { $0.displayName == "Manual owner" })
        #expect(model.state.identities.count == 1 && model.state.profiles.count == 1 && model.state.manualRoles.count == 1)
        #expect(exists(model, AppModel.managedProfilesCacheFile))
    }

    @Test func clearOfflineSaysSoAndDoesNotRefresh() async {
        let (model, http, _) = await readingModel(online: false)
        defer { cleanup(model) }
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Old discovered")]
        #expect(exists(model, AppModel.rolesCacheFile))
        let before = await http.requests.count
        await model.clearCache()
        #expect(model.cacheClear == .offline)
        #expect(model.cacheClear?.message == "Cache cleared. Reconnect to reload roles and policies.")
        #expect(await http.requests.count == before)
        #expect(!exists(model, AppModel.rolesCacheFile))
        #expect(model.state.identities.count == 1)
    }

    @Test func clearThatCannotDeleteOffersRetry() async throws {
        let (model, _, _) = await readingModel(online: false)
        defer { cleanup(model) }
        let cache = file(model, AppModel.rolesCacheFile)
        try? FileManager.default.removeItem(at: cache)
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        await model.clearCache()
        #expect(model.cacheClear == .failed)
        #expect(model.cacheClear?.message == "Couldn't clear all cached data.")
        try FileManager.default.removeItem(at: cache)
        await model.clearCache()
        #expect(model.cacheClear == .offline)
    }

    @Test func aRefreshFromBeforeTheClearCannotBringOldRowsBack() async {
        let http = StubHTTPClient()
        let role = #"{"value":[{"id":"e","roleDefinitionId":"role-def","directoryScopeId":"/","principalId":"p","roleDefinition":{"id":"role-def","displayName":"Stale read"}}]}"#
        await http.slow("GET", "https://", delay: .milliseconds(100), body: Data(role.utf8))
        let model = await makeModel(state: Self.state(), http: http)
        defer { cleanup(model) }
        // Control: without a clear, this read does produce the row.
        await model.refreshAll()
        #expect(model.roles(for: Sample.tenantKey).contains { $0.displayName == "Stale read" })
        let stale = Task { await model.refreshAll() }
        try? await Task.sleep(for: .milliseconds(30))
        await model.clearCache()
        await stale.value
        #expect(!model.roles(for: Sample.tenantKey).contains { $0.displayName == "Stale read" })
        #expect(!exists(model, AppModel.rolesCacheFile))
    }

    // MARK: Reset

    @Test func resetRemovesOwnedDataOnlyAndBlocksTheLegacyImport() async throws {
        let recovery = FakeRecovery()
        let notifier = ClosingNotifier()
        let model = await makeModel(state: Self.state(), notifier: notifier, recovery: recovery.services)
        defer { cleanup(model) }
        model.settings.panelTab = .azure
        model.settings.storedClientId = "11111111-1111-1111-1111-111111111111"
        await settle()
        let outside = Self.tempDir().appendingPathComponent("cli-settings.json")
        try Data("cli".utf8).write(to: outside)
        try Data("x".utf8).write(to: file(model, "state.json.bak"))
        try Data("x".utf8).write(to: file(model, "sentinel.txt"))
        try FileManager.default.createSymbolicLink(at: file(model, "notes-link"), withDestinationURL: outside)

        model.openResetReview()
        model.confirmReset(shown: model.resetReview!.inventory)
        await waitForReset(model)

        #expect(model.resetPhase == .finished)
        for name in AppDataFiles.all { #expect(!exists(model, name), "\(name)") }
        #expect(exists(model, "sentinel.txt") && exists(model, "notes-link"))
        #expect(FileManager.default.fileExists(atPath: outside.path))
        #expect(!ResetMarker.exists(in: model.store.directory))
        #expect(recovery.signIns == 0 && !recovery.loginItem)
        #expect(await notifier.removed == 1)
        #expect(model.settings.remainingOwnedKeys.isEmpty)
        let next = AppSettings(defaults: model.settings.defaults, managed: .none)
        #expect(next.clientId.isEmpty && next.panelTab == .all)
        #expect(model.settings.defaults.bool(forKey: AppSettings.legacyImportBlockedKey))

        // Late writers of the old session land nowhere.
        model.persist()
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Late")]
        await model.rescheduleNotifications()
        await settle()
        #expect(!exists(model, "state.json") && !exists(model, AppModel.rolesCacheFile))
        #expect(await notifier.scheduledAfterRemoval == 0)
    }

    @Test func unwritableMarkerDeletesNothing() async throws {
        let recovery = FakeRecovery()
        let model = await makeModel(state: Self.state(), recovery: recovery.services)
        defer { cleanup(model) }
        await settle()
        try FileManager.default.createDirectory(at: ResetMarker.url(in: model.store.directory), withIntermediateDirectories: true)
        await model.runReset()
        guard case .incomplete(let report) = model.resetPhase else { Issue.record("not incomplete"); return }
        #expect(report.markerProblem == .markerUnwritable)
        #expect(exists(model, "state.json"))
        #expect(recovery.signIns == 2 && recovery.loginItem)
    }

    @Test func lockedKeychainLeavesAnHonestIncompleteAndRetryFinishes() async {
        let recovery = FakeRecovery()
        recovery.removeError = errSecInteractionNotAllowed
        let model = await makeModel(state: Self.state(), recovery: recovery.services)
        defer { cleanup(model) }
        await settle()
        var completions = 0
        model.onResetComplete = { completions += 1 }
        await model.runReset()
        guard case .incomplete(let report) = model.resetPhase else { Issue.record("not incomplete"); return }
        #expect(report.problems == [.credentials: .keychainLocked])
        #expect(ResetProblem.keychainLocked.remedy == "Unlock your login keychain, then retry.")
        // What credential cleanup needs on retry is still there.
        #expect(exists(model, "state.json"))
        #expect(report.marker.status(.notifications) == .done && report.marker.status(.files) == .pending)
        #expect(ResetMarker.exists(in: model.store.directory))

        recovery.removeError = nil
        model.retryReset()
        await waitForReset(model)
        #expect(model.resetPhase == .finished)
        #expect(completions == 1)
        #expect(!exists(model, "state.json"))
    }

    @Test func launchWithAMarkerResumesBeforeAnythingElse() async throws {
        let dir = Self.tempDir()
        try GraphJSON.encoder.encode(Self.state()).write(to: dir.appendingPathComponent("state.json"))
        try Data("{}".utf8).write(to: dir.appendingPathComponent(AppModel.rolesCacheFile))
        var marker = ResetMarker()
        for step in [ResetStep.stopWork, .credentials, .notifications] { marker.set(step, .done) }
        try marker.write(in: dir)
        let model = await makeModel(directory: dir)
        defer { cleanup(model) }
        #expect(model.resetPhase == .finished)
        #expect(!model.stateLoaded && model.identities.isEmpty)
        #expect(!FileManager.default.fileExists(atPath: dir.appendingPathComponent("state.json").path))
        #expect(!ResetMarker.exists(in: dir))
    }

    @Test func resetWaitsForARequestAlreadySent() async {
        let model = await makeModel(state: Self.state(), recovery: FakeRecovery().services)
        defer { cleanup(model) }
        model.signInsInFlight = 1
        let run = Task { await model.runReset() }
        try? await Task.sleep(for: .milliseconds(100))
        #expect(model.resetPhase == .resetting(waiting: true))
        #expect(exists(model, "state.json"))
        model.signInsInFlight = 0
        await run.value
        #expect(model.resetPhase == .finished)
    }
}

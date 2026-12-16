import Testing
import Foundation
@testable import ElevateCore

@Suite struct DataRecoveryTests {
    func tempDir() -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("elevate-recovery-\(UUID().uuidString)")
        try! FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    private func key(_ identity: String, _ tenant: String, _ role: String) -> RoleKey {
        RoleKey(identityId: identity, tenantId: tenant, scope: .entraDirectory(roleDefinitionId: role, directoryScopeId: "/"))
    }

    // MARK: Inventory

    @Test func inventoryCountsPairsAndFavoritesOnce() {
        var state = AppState()
        state.identities = [Identity(id: "a", upn: "a@x", displayName: "A", homeTenantId: "t1"),
                            Identity(id: "b", upn: "b@x", displayName: "B", homeTenantId: "t1")]
        // The shared tenant counts once per account.
        state.tenants = [TenantContext(identityId: "a", tenantId: "t1", displayName: "T1", source: .home),
                         TenantContext(identityId: "b", tenantId: "t1", displayName: "T1", source: .home),
                         TenantContext(identityId: "a", tenantId: "t2", displayName: "T2", source: .discovered)]
        let entry = { (role: String) in ActivationProfile.Entry(roleKey: self.key("a", "t1", role)) }
        state.profiles = [
            ActivationProfile(name: "Ops", entries: [entry("r1"), entry("r2")]),
            ActivationProfile(name: "Audit", entries: [entry("r3"), entry("r4")], pinned: true),
            ActivationProfile(name: "Fav 1", entries: [entry("r1")], pinned: true),
            ActivationProfile(name: "Fav 2", entries: [entry("r2")], pinned: true),
            ActivationProfile(name: "Fav 3", entries: [entry("r3")], pinned: true),
            // A second pin of r1: a stale duplicate, counted as neither.
            ActivationProfile(name: "Fav 1 again", entries: [entry("r1")], pinned: true),
            ActivationProfile(name: "Published", entries: [entry("r5")], pinned: true, source: .managed),
        ]
        let inventory = ResetInventory(state: state)
        #expect(inventory == ResetInventory(accounts: 2, trackedTenants: 3, personalProfiles: 2, favorites: 3))
        #expect(inventory.lines.map(\.text) == ["2 accounts and 3 tracked tenants", "2 personal profiles and 3 favorites",
                                                "Saved sign-ins and app registration settings",
                                                "Preferences, shortcuts, history and cached data"])
    }

    @Test func inventoryUsesSingularsAndLeavesOutEmptyGroups() {
        #expect(ResetInventory().lines.map(\.text) == ["Saved sign-ins and app registration settings",
                                                       "Preferences, shortcuts, history and cached data"])
        #expect(ResetInventory(accounts: 1, trackedTenants: 1, favorites: 1).lines.map(\.text).prefix(2)
                == ["1 account and 1 tracked tenant", "1 favorite"])
    }

    @Test func unreadableInventoryNamesCategoriesWithoutCounts() {
        let lines = ResetInventory(state: AppState(), unreadable: true).lines.map(\.text)
        #expect(lines == ["Accounts and tracked tenants", "Personal profiles and favorites",
                          "Saved sign-ins and app registration settings", "Preferences, shortcuts, history and cached data"])
    }

    // MARK: Marker and run

    @Test func markerHoldsOnlyStepIdsAndStatus() throws {
        let dir = tempDir()
        var marker = ResetMarker()
        marker.set(.credentials, .done)
        try marker.write(in: dir)
        let json = try JSONSerialization.jsonObject(with: Data(contentsOf: ResetMarker.url(in: dir))) as! [String: Any]
        #expect(Set(json.keys) == ["version", "steps"])
        #expect(json["version"] as? Int == 1)
        #expect((json["steps"] as? [String: String])?["credentials"] == "done")
        #expect(ResetMarker.read(in: dir) == marker)
    }

    @Test func unreadableMarkerStillMeansResetPending() throws {
        let dir = tempDir()
        try Data("not json".utf8).write(to: ResetMarker.url(in: dir))
        #expect(ResetMarker.read(in: dir) == ResetMarker())
    }

    @Test func runWritesMarkerBeforeTheFirstStepAndRemovesItAfterVerify() async {
        let dir = tempDir()
        var seen: [ResetStep] = []
        let report = await ResetRun.run(in: dir) { step in
            if step == .stopWork { #expect(ResetMarker.exists(in: dir)) }
            seen.append(step)
            return nil
        } verify: {
            seen.append(.verify)
            return [:]
        }
        #expect(seen == ResetStep.allCases)
        #expect(report.succeeded)
        #expect(!ResetMarker.exists(in: dir))
    }

    @Test func unwritableMarkerRunsNothing() async throws {
        let dir = tempDir()
        // A folder where the marker belongs: the atomic write cannot replace it.
        try FileManager.default.createDirectory(at: ResetMarker.url(in: dir), withIntermediateDirectories: true)
        var ran = false
        let report = await ResetRun.run(in: dir) { _ in ran = true; return nil }
        #expect(!ran)
        #expect(report.markerProblem == .markerUnwritable)
        #expect(!report.succeeded)
    }

    @Test func failedCredentialsHoldBackFilesAndPreferencesAndRetryRunsOnlyTheRest() async {
        let dir = tempDir()
        var first: [ResetStep] = []
        let failed = await ResetRun.run(in: dir) { step in
            first.append(step)
            return step == .credentials ? .keychainLocked : nil
        }
        #expect(first == [.stopWork, .credentials, .notifications, .integrations])
        #expect(failed.problems == [.credentials: .keychainLocked])
        #expect(failed.marker.status(.files) == .pending)
        #expect(ResetMarker.exists(in: dir))

        var second: [ResetStep] = []
        let retried = await ResetRun.run(in: dir) { step in second.append(step); return nil }
        #expect(second == [.credentials, .files, .preferences])
        #expect(retried.succeeded)
        #expect(!ResetMarker.exists(in: dir))
    }

    @Test func dataFoundAgainByVerifyReopensItsStep() async {
        let dir = tempDir()
        let failed = await ResetRun.run(in: dir, perform: { _ in nil }, verify: { [.files: .failed] })
        #expect(failed.marker.status(.files) == .failed)
        #expect(failed.marker.status(.verify) == .failed)
        #expect(!failed.succeeded)
        var ran: [ResetStep] = []
        let retried = await ResetRun.run(in: dir) { step in ran.append(step); return nil }
        #expect(ran == [.files])
        #expect(retried.succeeded)
    }

    @Test func resumesAfterAKillBetweenAnySteps() async throws {
        for (index, _) in ResetStep.allCases.enumerated() {
            let dir = tempDir()
            var marker = ResetMarker()
            for step in ResetStep.allCases.prefix(index) { marker.set(step, .done) }
            try marker.write(in: dir)
            var ran: [ResetStep] = []
            let report = await ResetRun.run(in: dir) { step in ran.append(step); return nil }
            #expect(ran == Array(ResetStep.allCases.dropFirst(index)).filter { $0 != .verify })
            #expect(report.succeeded)
        }
    }

    // MARK: Files

    @Test func removesOnlyKnownFilesAndLeavesLinksAndSentinels() throws {
        let dir = tempDir()
        let outside = tempDir().appendingPathComponent("cli-settings.json")
        try Data("cli".utf8).write(to: outside)
        for name in ["state.json", "state.json.bak", "roles-cache.json", "managed-profiles.json", "sentinel.txt"] {
            try Data(name.utf8).write(to: dir.appendingPathComponent(name))
        }
        // A link in place of a known name must not take its target with it.
        try FileManager.default.createSymbolicLink(at: dir.appendingPathComponent("state.json.tmp"), withDestinationURL: outside)

        let problem = AppDataFiles.remove(AppDataFiles.all, in: dir)
        #expect(problem == .notOwned)
        #expect(AppDataFiles.remaining(AppDataFiles.all, in: dir) == ["state.json.tmp"])
        #expect(FileManager.default.fileExists(atPath: dir.appendingPathComponent("sentinel.txt").path))
        #expect(FileManager.default.fileExists(atPath: outside.path))
        #expect(FileManager.default.fileExists(atPath: dir.path))
    }

    @Test func absentFilesAreSuccess() {
        #expect(AppDataFiles.remove(AppDataFiles.all, in: tempDir()) == nil)
    }

    @Test func closedGateStopsStoreWrites() async throws {
        let dir = tempDir()
        let store = AppStateStore(directory: dir)
        store.writes.close()
        try await store.save(AppState())
        #expect(!FileManager.default.fileExists(atPath: dir.appendingPathComponent("state.json").path))
    }
}

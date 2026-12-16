import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Export and Import through the model, against temp folders, fake sign-in and no network.
@MainActor
struct AppModelTransferTests {
    static let home = "aaaaaaaa-0000-4000-8000-000000000001"
    static let accountId = "11111111-2222-4333-8444-555555555555.\(home)"

    /// An Azure CLI account, so signing in needs no app registration in the test settings.
    static func source() -> AppState {
        var state = AppState()
        state.identities = [Identity(id: accountId, upn: "alex@contoso.example", displayName: "Alex", homeTenantId: home, signInMethod: .azureCLI)]
        state.tenants = [TenantContext(identityId: accountId, tenantId: home, displayName: "Contoso", source: .home)]
        let key = RoleKey(identityId: accountId, tenantId: home, scope: .azureResource(
            scope: "/subscriptions/725ae7d5-bd42-5d86-a5e6-f3aabe3fe00d",
            roleDefinitionId: "/subscriptions/725ae7d5-bd42-5d86-a5e6-f3aabe3fe00d/providers/Microsoft.Authorization/roleDefinitions/b24988ac-6180-42a0-ab88-20f7382dd24c"))
        state.profiles = [ActivationProfile(name: "Ops", entries: [.init(roleKey: key)], lastJustification: "secret", pinned: true)]
        return state
    }

    private static func tempDir() -> URL {
        let url = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("elevate-transfer-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    /// Exports from a model holding `source()` and returns the file written.
    private func exported(password: String?) async throws -> URL {
        let model = await makeModel(state: Self.source())
        defer { cleanup(model) }
        model.openExport()
        #expect(model.exportDraft?.protect == true)       // on every time
        if let password {
            model.exportDraft?.password = password
            model.exportDraft?.confirm = password.decomposedStringWithCanonicalMapping
        } else {
            model.exportDraft?.protect = false
        }
        let url = Self.tempDir().appendingPathComponent(ExportWriter.suggestedName(encrypted: password != nil))
        await model.saveExport(to: url)
        #expect(model.exportSaved && model.transferPage == nil && model.exportDraft == nil)
        return url
    }

    @Test func exportRefusesMismatchedPasswordsAndAppStorage() async {
        let model = await makeModel(state: Self.source())
        defer { cleanup(model) }
        model.openExport()
        model.exportDraft?.password = "one"
        model.exportDraft?.confirm = "two"
        #expect(model.exportDraft?.canSave == false)
        model.exportDraft?.confirm = "one"
        await model.saveExport(to: model.store.directory.appendingPathComponent("copy.json"))
        #expect(model.exportDraft?.error != nil && !model.exportSaved)
        #expect(!FileManager.default.fileExists(atPath: model.store.directory.appendingPathComponent("copy.json").path))
    }

    @Test func encryptedExportImportsAfterUnlockAndStaysDisconnected() async throws {
        let url = try await exported(password: "Demo only – blå fjord")
        let tokens = FakeTokenProvider()
        let http = StubHTTPClient()
        let model = await makeModel(http: http, tokens: tokens)
        defer { cleanup(model) }
        model.openSettings(.general)
        await model.openImportFile(url)
        #expect(model.transferPage == .unlock)
        model.importSession?.password = "wrong"
        await model.unlockImport()
        #expect(model.importSession?.unlockError == TransferError.unlockFailure && model.importSession?.password == "")
        model.importSession?.password = "Demo only – blå fjord"
        await model.unlockImport()
        #expect(model.transferPage == .review)
        let plan = try #require(model.importSession?.plan)
        #expect(plan.newAccounts.count == 1 && plan.profiles.map(\.outcome) == [.new])
        #expect(model.pendingImportReviews.isEmpty)

        await model.commitImport()
        #expect(model.transferPage == .result)
        let identity = try #require(model.identity(Self.accountId))
        #expect(identity.state == .disconnected && model.signInNeeded.contains(Self.accountId))
        #expect(model.state.profiles.first?.lastJustification == nil)
        #expect(!FileManager.default.fileExists(atPath: model.store.directory.appendingPathComponent(ImportJournal.fileName).path))

        // Nothing is sent for an account that has not signed in here.
        let key = model.state.profiles[0].entries[0].roleKey
        #expect(model.activationSkipReason(key) == "Sign in to this account first")
        let outcomes = await model.activate([ActivationRequest(roleKey: key, duration: .seconds(3600), justification: "x")])
        #expect(outcomes.isEmpty)
        #expect(await http.requests.isEmpty)

        // Still disconnected after a restart, and not reported as a lost sign-in.
        let again = await makeModel(tokens: tokens, directory: model.store.directory)
        #expect(again.identity(Self.accountId)?.state == .disconnected && again.signInNeeded.contains(Self.accountId))
        #expect(again.notice == nil)

        // The same id from another home tenant is refused; the right one connects it.
        await tokens.setNextSignIn(Identity(id: Self.accountId, upn: "alex@contoso.example", displayName: "Alex", homeTenantId: "bbbbbbbb-0000-4000-8000-000000000002"))
        #expect(await again.retrySignIn(identity) == false)
        #expect(again.identity(Self.accountId)?.state == .disconnected)
        await tokens.setNextSignIn(Identity(id: Self.accountId, upn: "alex@contoso.example", displayName: "Alex", homeTenantId: Self.home))
        #expect(await again.retrySignIn(identity))
        #expect(again.identity(Self.accountId)?.state == nil && !again.signInNeeded.contains(Self.accountId))
        model.closeImport()
        #expect(model.importSession == nil && model.transferPage == nil)
    }

    @Test func plaintextReimportChangesNothing() async throws {
        let url = try await exported(password: nil)
        let model = await makeModel(state: Self.source())
        defer { cleanup(model) }
        let before = model.state
        await model.openImportFile(url)
        #expect(model.transferPage == .review)
        #expect(model.importSession?.plan?.hasChanges == false)
        #expect(model.state == before)
    }

    @Test func aFailedWriteLeavesTheConfigurationAsItWas() async throws {
        let url = try await exported(password: nil)
        let model = await makeModel(state: AppState())
        defer { cleanup(model) }
        await model.openImportFile(url)
        // The state file cannot be replaced: a folder stands where it goes.
        let stateFile = model.store.directory.appendingPathComponent("state.json")
        try? FileManager.default.removeItem(at: stateFile)
        try FileManager.default.createDirectory(at: stateFile.appendingPathComponent("blocker"), withIntermediateDirectories: true)
        await model.commitImport()
        #expect(model.importSession?.commitError == "Couldn't import. Your configuration wasn't changed.")
        #expect(model.state == AppState() && model.transferPage == .review)
        #expect(!FileManager.default.fileExists(atPath: model.store.directory.appendingPathComponent(ImportJournal.fileName).path))
    }

    @Test func anInterruptedImportIsUndoneAtLaunch() async throws {
        let dir = Self.tempDir()
        let previous = Self.source()
        try await AppStateStore(directory: dir).save(AppState())          // the half-written import
        try ImportJournal(state: previous, hideNotificationDetails: true).write(in: dir)
        let model = await makeModel(directory: dir)
        defer { cleanup(model) }
        #expect(model.state.identities.map(\.id) == previous.identities.map(\.id))
        #expect(model.settings.hideNotificationDetails)
        #expect(!FileManager.default.fileExists(atPath: dir.appendingPathComponent(ImportJournal.fileName).path))
    }

    @Test func aBrokenFileChangesNothingAndBacksOut() async throws {
        let dir = Self.tempDir()
        let url = dir.appendingPathComponent("broken.json")
        try Data(#"{"format": "elevate.configuration", "version": 2}"#.utf8).write(to: url)
        let model = await makeModel(state: Self.source())
        defer { cleanup(model) }
        model.openSettings(.general)
        await model.openImportFile(url)
        #expect(model.transferPage == .failed(.unsupportedVersion))
        #expect(model.handleEscape())
        #expect(model.transferPage == nil && model.importSession == nil && model.showingSettings)
    }

    @Test func exportFromTheResetReviewReturnsThereAndResetKeepsTheFile() async throws {
        let model = await makeModel(state: Self.source(), recovery: FakeRecovery().services)
        defer { cleanup(model) }
        model.openResetReview()
        model.openExport(fromReset: true)
        model.exportDraft?.protect = false
        let url = Self.tempDir().appendingPathComponent("before-reset.json")
        await model.saveExport(to: url)
        #expect(model.resetReview != nil && model.transferPage == nil && model.resetExportSaved && model.resetPhase == nil)
        try ImportJournal(state: AppState(), hideNotificationDetails: false).write(in: model.store.directory)
        model.confirmReset(shown: model.resetReview!.inventory)
        for _ in 0..<200 where model.resetPhase != .finished { try? await Task.sleep(for: .milliseconds(10)) }
        #expect(model.resetPhase == .finished)
        #expect(FileManager.default.fileExists(atPath: url.path))
        #expect(!FileManager.default.fileExists(atPath: model.store.directory.appendingPathComponent(ImportJournal.fileName).path))
    }
}

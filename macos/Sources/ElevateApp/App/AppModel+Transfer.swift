import Foundation
import ElevateCore

/// The Export and Import pages of Settings → General. General stays selected underneath.
enum TransferPage: Equatable {
    case export
    case unlock
    /// The file could not be read; the error says why.
    case failed(TransferError)
    case review
    case conflict(String)          // file profile id
    case registration(String)      // home account id
    case pins
    case result
}

struct ExportDraft: Equatable {
    /// On every time the page opens.
    var protect = true
    var password = ""
    var confirm = ""
    var summary: ConfigurationTransfer.ExportSummary
    var saving = false
    var error: String?
    /// Opened from the reset review: saving returns there.
    var returnsToReset = false

    /// Save is enabled only with two matching, non-empty passwords, or with protection off.
    var canSave: Bool {
        !saving && (!protect || (!password.isEmpty && password.precomposedStringWithCanonicalMapping == confirm.precomposedStringWithCanonicalMapping))
    }
    var passwordMismatch: Bool { protect && !confirm.isEmpty && password.precomposedStringWithCanonicalMapping != confirm.precomposedStringWithCanonicalMapping }
}

struct ImportSession: Equatable {
    /// The chosen file's last path component: shown, never a path.
    var fileName: String
    var encrypted = false
    /// The envelope waiting for its password.
    var envelope: Data?
    var password = ""
    var unlockError: String?
    var file: ConfigurationFile?
    var plan: ConfigurationTransfer.Plan?
    var decisions = ConfigurationTransfer.Decisions()
    /// Review items opened and confirmed: "conflict:<id>", "registration:<id>", "pins".
    var reviewed: Set<String> = []
    var working = false
    /// The plan was rebuilt at Import because something changed since it was reviewed.
    var updated = false
    var commitError: String?
    var result: ConfigurationTransfer.Result?
    /// Ids of the accounts this import added, for the result's Sign in and Set up.
    var addedAccounts: [String] = []
    /// Started from onboarding: Done returns there.
    var fromWelcome = false
}

extension TransferError {
    /// The page title and text for a file that could not be read. No content, path or id.
    var page: (title: String, text: String) {
        switch self {
        case .unsupportedVersion:
            ("Unsupported file version", "This file was created with a newer version of Elevate. Update Elevate or choose a compatible export. No changes were made.")
        case .tooLarge:
            ("File too large", "Elevate configuration files are much smaller than this one. Choose another file. No changes were made.")
        case .notConfiguration, .malformed:
            ("Not an Elevate configuration", "This file isn't a configuration exported from Elevate, or it is damaged. Choose another file. No changes were made.")
        case .invalid, .brokenReference:
            ("File can't be used", "This file contains details Elevate can't accept, such as an unknown field or a missing reference. Choose another export. No changes were made.")
        case .cannotUnlock:
            ("Couldn't unlock this file", Self.unlockFailure)
        }
    }

    static let unlockFailure = "Couldn't unlock this file. Check the password or choose another copy. No changes were made."
}

@MainActor
extension AppModel {
    // MARK: Export

    /// What Export would write now.
    var exportPreview: (file: ConfigurationFile, summary: ConfigurationTransfer.ExportSummary) {
        // The user's own default registration only: never the organization's or the shared app's.
        let personal = settings.isClientIdManaged || usesSharedApp ? nil : settings.storedClientId
        return ConfigurationTransfer.export(state: state, hideNotificationDetails: settings.hideNotificationDetails,
                                            personalClientId: personal)
    }

    /// Unreadable saved state would export a misleading, partial file, so Export is unavailable.
    var canExport: Bool { stateLoaded && !stateUnreadable }

    func openExport(fromReset: Bool = false) {
        guard canExport, !transferBusy else { return }
        exportSaved = false
        resetExportSaved = false
        exportDraft = ExportDraft(summary: exportPreview.summary, returnsToReset: fromReset)
        transferPage = .export
    }

    var transferBusy: Bool { exportDraft?.saving == true || importSession?.working == true }

    /// Builds, encrypts and writes the file to `url`, chosen in the save panel. Success is shown only
    /// once the write has finished; a failure keeps the page so the user can retry or pick another
    /// place. Protection is never dropped because encryption failed.
    func saveExport(to url: URL) async {
        guard var draft = exportDraft, draft.canSave else { return }
        draft.saving = true
        draft.error = nil
        exportDraft = draft
        let plaintext = exportPreview.file.encoded()
        let password = draft.protect ? draft.password : nil
        let storage = store.directory
        let outcome: Error? = await Task.detached {
            do {
                let data = try password.map { try ConfigurationEnvelope.seal(plaintext, password: $0) } ?? plaintext
                try ExportWriter.write(data, to: url, forbidden: [storage])
                return nil
            } catch {
                return error
            }
        }.value
        guard exportDraft != nil else { return }
        if let outcome {
            exportDraft?.saving = false
            exportDraft?.error = outcome as? ExportWriter.Failure == .insideAppStorage
                ? "Choose a location outside Elevate's own data folder. Reset removes that folder."
                : "Couldn't save the file. Try again or choose another location."
            logError("Export: the file could not be written")
            return
        }
        let toReset = draft.returnsToReset
        exportDraft = nil
        transferPage = nil
        if toReset {
            resetExportSaved = true
            refreshResetReview()
        } else {
            exportSaved = true
        }
    }

    // MARK: Import

    /// Reads the file chosen in the open panel. Classifying and checking it runs off the main
    /// thread; nothing is written, signed in or fetched.
    func openImportFile(_ url: URL, fromWelcome: Bool = false) async {
        guard resetPhase == nil, cacheClear != .clearing, !transferBusy else { return }
        exportSaved = false
        var session = ImportSession(fileName: url.lastPathComponent, fromWelcome: fromWelcome || importSession?.fromWelcome == true)
        session.working = true
        importSession = session
        let opened: Result<ConfigurationFile.Opened, Error> = await Task.detached {
            Result(catching: { try ConfigurationFile.open(ExportWriter.read(url)) })
        }.value
        guard importSession?.fileName == session.fileName, importSession?.working == true else { return }
        session.working = false
        switch opened {
        case .success(.plain(let file)):
            session.file = file
            importSession = session
            buildImportPlan()
            transferPage = .review
        case .success(.encrypted(let envelope)):
            session.encrypted = true
            session.envelope = envelope
            importSession = session
            transferPage = .unlock
        case .failure(let error):
            importSession = session
            transferPage = .failed(error as? TransferError ?? .malformed)
            logError("Import: the file could not be read (\(error as? TransferError ?? .malformed))")
        }
    }

    /// Decrypts with the typed password off the main thread. A wrong password and a changed file
    /// fail alike; the password is cleared either way.
    func unlockImport() async {
        guard var session = importSession, let envelope = session.envelope, !session.password.isEmpty, !session.working else { return }
        let password = session.password
        session.password = ""
        session.working = true
        session.unlockError = nil
        importSession = session
        let result: Result<ConfigurationFile, Error> = await Task.detached {
            Result(catching: { try ConfigurationFile.unlock(envelope, password: password) })
        }.value
        guard importSession?.envelope == envelope else { return }
        importSession?.working = false
        switch result {
        case .success(let file):
            importSession?.file = file
            importSession?.envelope = nil
            buildImportPlan()
            transferPage = .review
        case .failure(TransferError.cannotUnlock):
            importSession?.unlockError = TransferError.unlockFailure
        case .failure(let error):
            transferPage = .failed(error as? TransferError ?? .invalid)
        }
    }

    /// This device as the planner sees it: state, policy and the device's own values.
    var importDestination: ConfigurationTransfer.Destination {
        ConfigurationTransfer.Destination(
            state: state, managedProfiles: managedProfiles,
            allowedMethods: managed.allowedSignInMethods,
            allowedTenantIds: allowedTenantIds, clientIdManaged: settings.isClientIdManaged,
            defaultClientId: effectiveClientId(for: .ownApp), hideNotificationDetails: settings.hideNotificationDetails)
    }

    func buildImportPlan() {
        guard let file = importSession?.file else { return }
        importSession?.plan = ConfigurationTransfer.plan(file, into: importDestination)
    }

    /// Review items still to be opened and confirmed before Import is enabled.
    var pendingImportReviews: [String] {
        guard let session = importSession, let plan = session.plan else { return [] }
        var items = plan.conflicts.map { "conflict:\($0.file.id)" } + plan.registrations.map { "registration:\($0.file.homeAccountId)" }
        if plan.pinOverflow(session.decisions) { items.append("pins") }
        return items.filter { !session.reviewed.contains($0) }
    }

    func openImportReview(_ page: TransferPage) { transferPage = page }

    /// Continue / Return to review on a review page: its choice counts as made.
    func confirmImportReview(_ item: String) {
        importSession?.reviewed.insert(item)
        transferPage = .review
    }

    /// Applies the reviewed plan once. The plan is rebuilt first against the current state and
    /// policy; if it changed, the new one is shown and nothing is written. The previous state goes
    /// to a journal first, so a failed or interrupted write leaves the configuration as it was.
    func commitImport() async {
        guard var session = importSession, let file = session.file, let reviewed = session.plan, !session.working,
              pendingImportReviews.isEmpty, resetPhase == nil, cacheClear != .clearing else { return }
        let current = ConfigurationTransfer.plan(file, into: importDestination)
        guard current == reviewed else {
            importSession?.plan = current
            importSession?.updated = true
            importSession?.reviewed = []
            return
        }
        session.working = true
        session.commitError = nil
        importSession = session
        defer { importSession?.working = false }
        let previous = state, previousHide = settings.hideNotificationDetails
        let (next, result) = ConfigurationTransfer.apply(reviewed, decisions: session.decisions, to: previous)
        let directory = store.directory
        do {
            try ImportJournal(state: previous, hideNotificationDetails: previousHide).write(in: directory)
        } catch {
            importSession?.commitError = "Couldn't import. Your configuration wasn't changed."
            logError("Import: the rollback journal could not be written")
            return
        }
        state = next
        do {
            try await persistNow()
        } catch {
            state = previous
            persist()
            try? ImportJournal.remove(in: directory)
            importSession?.commitError = "Couldn't import. Your configuration wasn't changed."
            logError("Import: the configuration could not be saved")
            return
        }
        if reviewed.privacy != nil, session.decisions.adoptPrivacy, let value = reviewed.privacy?.file {
            setHideNotificationDetails(value)
        }
        do { try ImportJournal.remove(in: directory) } catch { logError("Import: the rollback journal could not be removed") }
        let added = Set(previous.identities.map(\.id))
        let newAccounts = next.identities.filter { !added.contains($0.id) }
        // They wait for their own sign-in: no refresh, token lookup or activation until then.
        signInNeeded.formUnion(newAccounts.map(\.id))
        importSession?.addedAccounts = newAccounts.map(\.id)
        importSession?.result = result
        importSession?.password = ""
        transferPage = .result
        // Tenants added to accounts already signed in are read the usual way.
        let readable = next.tenants.filter { !previous.tenants.map(\.id).contains($0.id) && !signInNeeded.contains($0.identityId) }
        if isOnline, !readable.isEmpty { Task { for tenant in readable { await self.refresh(tenant.id, interactive: false) } } }
    }

    /// An import interrupted between its journal and its last write is undone at launch, before
    /// anything reads the state.
    func recoverInterruptedImport() async {
        let directory = store.directory
        do {
            guard let journal = try ImportJournal.read(in: directory) else { return }
            try await store.save(journal.state)
            settings.hideNotificationDetails = journal.hideNotificationDetails
            try ImportJournal.remove(in: directory)
            notice = "An unfinished import was undone. Your previous configuration is back."
            logError("Import: an interrupted import was rolled back")
        } catch {
            logError("Import: an interrupted import could not be rolled back")
        }
    }

    // MARK: Navigation

    /// One step back: a review page returns to the summary; anything else leaves Export or Import
    /// without changing anything. Export opened from the reset review goes back to it.
    func transferBack() {
        guard !transferBusy, let page = transferPage else { return }
        switch page {
        case .conflict, .registration, .pins: transferPage = .review
        case .export:
            // From the reset review, the review shows again with Cancel focused.
            exportDraft = nil
            transferPage = nil
        default: closeImport()
        }
    }

    /// Cancel or Done: drops the file, its password and every choice made on it.
    func closeImport() {
        guard importSession?.working != true else { return }
        let toWelcome = importSession?.fromWelcome == true
        importSession = nil
        transferPage = nil
        if toWelcome { closeSettings() }
    }

    /// Leaves Export and Import as Settings is closed or another section opened.
    func dropTransfer() {
        guard !transferBusy else { return }
        exportDraft = nil
        importSession = nil
        transferPage = nil
        exportSaved = false
    }
}

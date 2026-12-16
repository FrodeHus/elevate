import SwiftUI
import AppKit
import UniformTypeIdentifiers
import ElevateCore

// Export configuration and Import configuration: pages of Settings → General. The only windows
// are the native Save and Open panels.

enum TransferPanels {
    static let elevateType = UTType(filenameExtension: "elevate", conformingTo: .data) ?? .data

    /// The native Save panel, with its own overwrite confirmation. Nil on Cancel.
    @MainActor static func chooseExportDestination(encrypted: Bool) -> URL? {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = ExportWriter.suggestedName(encrypted: encrypted)
        panel.allowedContentTypes = [encrypted ? elevateType : .json]
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        return panel.runModal() == .OK ? panel.url : nil
    }

    /// The native Open panel, one file. Nil on Cancel.
    @MainActor static func chooseImportFile() -> URL? {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        panel.allowedContentTypes = [elevateType, .json]
        return panel.runModal() == .OK ? panel.url : nil
    }

    /// Open panel, then the file, in Settings → General. Cancel changes nothing.
    @MainActor static func startImport(_ model: AppModel, fromWelcome: Bool = false) {
        guard let url = chooseImportFile() else { return }
        if fromWelcome || !model.showingSettings { model.openSettings(.general) }
        Task { await model.openImportFile(url, fromWelcome: fromWelcome) }
    }
}

// MARK: General rows

/// Settings → General → Data & recovery: four full-width rows. Only Clear cache acts at once.
struct DataRecoverySection: View {
    @Environment(AppModel.self) private var model
    @FocusState private var resetLinkFocused: Bool

    var body: some View {
        let clearing = model.cacheClear == .clearing
        let busy = clearing || model.transferBusy
        Section("Data & recovery") {
            NavigationRow(symbol: "square.and.arrow.up", title: "Export configuration",
                          detail: model.canExport ? "Save accounts, tenants, profiles and preferences."
                              : "Unavailable because saved data can't be read.") { model.openExport() }
                .disabled(busy || !model.canExport)
            NavigationRow(symbol: "square.and.arrow.down", title: "Import configuration",
                          detail: "Review a saved file before merging changes.") { TransferPanels.startImport(model) }
                .disabled(busy)
            LabeledContent {
                Button(clearing ? "Clearing…" : "Clear cache") { Task { await model.clearCache() } }
                    .disabled(busy)
            } label: {
                Label {
                    Text("Cached data")
                    Text("Reload roles and policies. Keep your accounts and preferences.")
                } icon: { Image(systemName: "archivebox") }
            }
            if let outcome = model.cacheClear, let message = outcome.message {
                let failed = outcome == .failed
                HStack(spacing: 8) {
                    Label(message, systemImage: failed ? "exclamationmark.triangle" : "checkmark.circle")
                        .font(.callout)
                        .foregroundStyle(failed ? PanelTheme.danger : .secondary)
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 8)
                    if failed {
                        Button("Retry") { Task { await model.clearCache() } }
                        Button("Dismiss") { model.cacheClear = nil }
                    }
                }
            }
            NavigationRow(symbol: "exclamationmark.circle", title: "Reset Elevate",
                          detail: "Remove all personal data from this app.", tint: PanelTheme.danger) { model.openResetReview() }
                .disabled(busy)
                .focused($resetLinkFocused)
            if model.exportSaved {
                VStack(alignment: .leading, spacing: 4) {
                    Label("Configuration exported", systemImage: "checkmark").font(.headline).foregroundStyle(PanelTheme.active)
                    Text("Keep the file and password in separate places.").foregroundStyle(.secondary)
                }
                .accessibilityElement(children: .combine)
                .onAppear { AccessibilityNotification.Announcement("Configuration exported").post() }
            }
        }
        .onAppear {
            if model.focusResetLink { resetLinkFocused = true; model.focusResetLink = false }
        }
        .onChange(of: model.cacheClear) { _, outcome in
            if let text = outcome == .clearing ? "Clearing…" : outcome?.message {
                AccessibilityNotification.Announcement(text).post()
            }
        }
        // A success is news once; a failure stays until it is retried or dismissed.
        .onDisappear {
            if let outcome = model.cacheClear, outcome != .failed, outcome != .clearing { model.cacheClear = nil }
        }
    }
}

/// A full-width row that opens a page: icon, title, detail and one trailing chevron, one hit target.
struct NavigationRow: View {
    let symbol: String
    let title: String
    let detail: String
    var tint: Color?
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Label {
                    Text(title).foregroundStyle(tint ?? .primary)
                    Text(detail).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                } icon: { Image(systemName: symbol).foregroundStyle(tint ?? PanelTheme.accent) }
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.caption.weight(.semibold)).foregroundStyle(tint ?? .secondary)
                    .accessibilityHidden(true)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .accessibilityHint(detail)
    }
}

// MARK: Page frame

/// One scrolling column and a footer that stays reachable.
private struct TransferPageFrame<Content: View, Footer: View>: View {
    let title: String
    @ViewBuilder let content: Content
    @ViewBuilder let footer: Footer

    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Text(title).font(.title2.bold()).accessibilityAddTraits(.isHeader)
                    content
                }
                .fixedSize(horizontal: false, vertical: true)
                .padding(16)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            HStack(spacing: 8) { Spacer(minLength: 0); footer }
                .controlSize(.large)
                .padding(12)
        }
    }
}

private struct Card<Content: View>: View {
    @ViewBuilder let content: Content
    var body: some View {
        VStack(alignment: .leading, spacing: 8) { content }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
    }
}

/// The page shown in place of General while Export or Import is open.
struct TransferView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        switch model.transferPage {
        case .export: ExportView()
        case .unlock: UnlockView()
        case .failed(let error): ImportFailedView(error: error)
        case .review: ImportReviewView()
        case .conflict(let id): ConflictView(fileId: id)
        case .registration(let id): RegistrationReviewView(accountId: id)
        case .pins: PinsView()
        case .result: ImportResultView()
        case nil: EmptyView()
        }
    }
}

// MARK: Export

private struct ExportView: View {
    @Environment(AppModel.self) private var model
    @FocusState private var passwordFocused: Bool

    var body: some View {
        let draft = model.exportDraft ?? ExportDraft(summary: .init())
        TransferPageFrame(title: "Export configuration") {
            Text("Move your setup between Macs and Windows PCs. You'll sign in again on the new device.")
                .foregroundStyle(.secondary)
            Card {
                ForEach(Array(draft.summary.lines.enumerated()), id: \.offset) { _, line in
                    Label(line.text, systemImage: line.symbol)
                }
            }
            Label("Excludes credentials, past justifications, activity, cached data and organization-managed settings.", systemImage: "info.circle")
                .foregroundStyle(.secondary)
            if let skipped = draft.summary.skippedNote {
                Label(skipped, systemImage: "exclamationmark.triangle").foregroundStyle(PanelTheme.attention)
            }
            Divider()
            Toggle(isOn: Binding(get: { draft.protect }, set: { on in
                model.exportDraft?.protect = on
                // Turning protection off never keeps a password around.
                if !on { model.exportDraft?.password = ""; model.exportDraft?.confirm = "" }
            })) {
                Text("Protect with a password").font(.headline)
            }
            .toggleStyle(.switch)
            .disabled(draft.saving)
            if draft.protect {
                ViewThatFits(in: .horizontal) {
                    HStack(alignment: .top, spacing: 12) { passwordFields(draft) }
                    VStack(alignment: .leading, spacing: 8) { passwordFields(draft) }
                }
                if draft.passwordMismatch {
                    Text("The passwords don't match.").foregroundStyle(PanelTheme.danger)
                } else if !draft.password.isEmpty, draft.password.count < 14 {
                    Text("Use at least 14 characters for a strong passphrase.").foregroundStyle(PanelTheme.attention)
                }
                Text("Use a unique passphrase. Elevate can't recover it. The file contains account, tenant and role details.")
                    .foregroundStyle(.secondary)
            } else {
                HStack(alignment: .top, spacing: 8) {
                    Image(systemName: "exclamationmark.circle").foregroundStyle(PanelTheme.attention).accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Anyone with this file can read it.").font(.headline).foregroundStyle(PanelTheme.attention)
                        Text("Account names, tenant IDs and privileged role assignments may reveal customer relationships. Choose a private location.")
                            .foregroundStyle(.secondary)
                    }
                }
                .accessibilityElement(children: .combine)
            }
            if let error = draft.error {
                Text(error).foregroundStyle(PanelTheme.danger)
                    .onAppear { AccessibilityNotification.Announcement(error).post() }
            }
        } footer: {
            if draft.saving { ProgressView().controlSize(.small).accessibilityLabel("Saving") }
            Button("Cancel") { model.transferBack() }.disabled(draft.saving)
            Button(draft.protect ? "Save encrypted file" : "Save unencrypted") {
                guard let url = TransferPanels.chooseExportDestination(encrypted: draft.protect) else { return }
                Task { await model.saveExport(to: url) }
            }
            .buttonStyle(.borderedProminent)
            .disabled(!draft.canSave)
        }
        .onAppear { passwordFocused = true }
    }

    @ViewBuilder private func passwordFields(_ draft: ExportDraft) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Password").foregroundStyle(.secondary)
            SecureField("Password", text: Binding(get: { draft.password }, set: { model.exportDraft?.password = $0 }))
                .labelsHidden().focused($passwordFocused)
        }
        VStack(alignment: .leading, spacing: 4) {
            Text("Confirm password").foregroundStyle(.secondary)
            SecureField("Confirm password", text: Binding(get: { draft.confirm }, set: { model.exportDraft?.confirm = $0 }))
                .labelsHidden()
        }
    }
}

// MARK: Import: unlock and failure

private struct UnlockView: View {
    @Environment(AppModel.self) private var model
    @FocusState private var focused: Bool

    var body: some View {
        let session = model.importSession
        let working = session?.working == true
        TransferPageFrame(title: "Unlock configuration") {
            Label(session?.fileName ?? "", systemImage: "lock").font(.headline)
            Text("Enter the password used when this file was exported. You can review the contents before importing.")
                .foregroundStyle(.secondary)
            VStack(alignment: .leading, spacing: 4) {
                Text("File password").foregroundStyle(.secondary)
                SecureField("File password", text: Binding(get: { model.importSession?.password ?? "" }, set: { model.importSession?.password = $0 }))
                    .labelsHidden().focused($focused)
                    .onSubmit { Task { await model.unlockImport() } }
                    .disabled(working)
            }
            if let error = session?.unlockError {
                Text(error).foregroundStyle(PanelTheme.danger)
                    .onAppear { AccessibilityNotification.Announcement(error).post() }
            }
            Button("Choose another file") { TransferPanels.startImport(model) }.disabled(working)
        } footer: {
            if working { ProgressView().controlSize(.small); Text("Unlocking…").foregroundStyle(.secondary) }
            Button("Cancel") { model.closeImport() }.disabled(working)
            Button("Review import") { Task { await model.unlockImport() } }
                .buttonStyle(.borderedProminent)
                .disabled(working || session?.password.isEmpty != false)
        }
        .onAppear { focused = true }
    }
}

private struct ImportFailedView: View {
    @Environment(AppModel.self) private var model
    let error: TransferError

    var body: some View {
        TransferPageFrame(title: "Can't import this file") {
            Label { Text(error.page.title).font(.headline) } icon: {
                Image(systemName: "exclamationmark.circle").foregroundStyle(PanelTheme.danger)
            }
            Text(error.page.text).foregroundStyle(.secondary)
        } footer: {
            Button("Cancel") { model.closeImport() }
            Button("Choose another file") { TransferPanels.startImport(model) }.buttonStyle(.borderedProminent)
        }
        .onAppear { AccessibilityNotification.Announcement("Can't import this file. \(error.page.title)").post() }
    }
}

// MARK: Import: review

extension AppModel {
    /// "Contributor" and "/subscriptions/… · Contoso / sam@contoso.example" for one entry: account,
    /// tenant, role and exact scope together, so two look-alike entries are told apart.
    func importEntryText(_ key: RoleKey, file: ConfigurationFile?) -> (title: String, detail: String) {
        let wire = ConfigurationTransfer.wireScope(key.scope)
        let named = role(for: key)?.displayName
            ?? state.manualRoles.first { $0.tenantKey == key.tenantKey && $0.scope == key.scope }?.displayName
            ?? file?.manualRoles.first { $0.key.account == key.identityId && $0.key.tenantId == key.tenantId && $0.key.scope == wire }?.displayName
        let scope: String, kind: String
        switch key.scope {
        case .entraDirectory(let def, let dir): kind = "Entra role \(def)"; scope = dir == "/" ? "Directory" : dir
        case .azureResource(let path, _): kind = "Azure role"; scope = path
        case .group(let gid, let access): kind = "Group \(access.rawValue)"; scope = gid
        case .appRole(let sp, let role): kind = "App role \(role)"; scope = sp
        }
        let tenantName = tenant(key.tenantKey)?.displayName ?? file?.tenants.first { $0.account == key.identityId && $0.tenantId == key.tenantId }?.displayName ?? key.tenantId
        let upn = identity(key.identityId)?.upn ?? file?.accounts.first { $0.homeAccountId == key.identityId }?.upn ?? key.identityId
        return (named ?? kind, "\(scope) · \(tenantName) / \(upn)")
    }
}

private struct ImportReviewView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let session = model.importSession
        if let session, let plan = session.plan, let file = session.file {
            let pending = model.pendingImportReviews
            let newAccounts = plan.newAccounts.count
            TransferPageFrame(title: "Review import") {
                VStack(alignment: .leading, spacing: 2) {
                    Text(session.fileName).font(.headline)
                    Text([file.exportedAt.formatted(date: .abbreviated, time: .omitted), file.platform.rawValue,
                          session.encrypted ? "Encrypted" : "Not encrypted"].joined(separator: " · "))
                        .foregroundStyle(.secondary)
                }
                .accessibilityElement(children: .combine)
                if session.updated {
                    Label("Something changed on this device since you reviewed this file. Check the changes, then import again.",
                          systemImage: "exclamationmark.triangle").foregroundStyle(PanelTheme.attention)
                        .onAppear { AccessibilityNotification.Announcement("Something changed on this device. Review the import again.").post() }
                }
                Card { CountsTable(plan: plan) }
                if !plan.conflicts.isEmpty {
                    reviewRow(Plural.count(plan.conflicts.count, "profile name conflict"),
                              done: plan.conflicts.allSatisfy { session.reviewed.contains("conflict:\($0.file.id)") }) {
                        if let next = plan.conflicts.first(where: { pending.contains("conflict:\($0.file.id)") }) ?? plan.conflicts.first {
                            model.openImportReview(.conflict(next.file.id))
                        }
                    }
                }
                if !plan.registrations.isEmpty {
                    reviewRow(Plural.count(plan.registrations.count, "custom app registration"),
                              done: plan.registrations.allSatisfy { session.reviewed.contains("registration:\($0.file.homeAccountId)") }) {
                        if let next = plan.registrations.first(where: { pending.contains("registration:\($0.file.homeAccountId)") }) ?? plan.registrations.first {
                            model.openImportReview(.registration(next.file.homeAccountId))
                        }
                    }
                }
                if plan.pinOverflow(session.decisions) {
                    reviewRow("More pinned profiles than Quick access holds", done: session.reviewed.contains("pins")) {
                        model.openImportReview(.pins)
                    }
                }
                ImportDetails(plan: plan, file: file, decisions: session.decisions)
                if let privacy = plan.privacy {
                    Toggle(isOn: Binding(get: { model.importSession?.decisions.adoptPrivacy == true },
                                         set: { model.importSession?.decisions.adoptPrivacy = $0 })) {
                        Text("Use the file's notification setting")
                        Text(privacy.file ? "Alerts will hide role, tenant and account names."
                             : "Alerts will show role, tenant and account names. This device currently hides them.")
                    }
                }
                Divider()
                if newAccounts > 0 {
                    Text("Existing sign-ins stay connected. Sign in to verify the \(Plural.count(newAccounts, "new account")) and check access. No roles will activate.")
                        .foregroundStyle(.secondary)
                } else {
                    Text("Existing sign-ins stay connected. No roles will activate.").foregroundStyle(.secondary)
                }
                if plan.privacy == nil || session.decisions.adoptPrivacy == false {
                    Text("Notification privacy is unchanged.").font(.callout).foregroundStyle(.secondary)
                }
                if !pending.isEmpty {
                    Text("Review each item marked Review to continue.").font(.callout).foregroundStyle(PanelTheme.attention)
                }
                if let error = session.commitError {
                    Text(error).foregroundStyle(PanelTheme.danger)
                        .onAppear { AccessibilityNotification.Announcement(error).post() }
                }
            } footer: {
                if session.working { ProgressView().controlSize(.small).accessibilityLabel("Importing") }
                Button("Cancel") { model.closeImport() }.disabled(session.working)
                if plan.hasChanges {
                    Button("Import configuration") { Task { await model.commitImport() } }
                        .buttonStyle(.borderedProminent)
                        .disabled(!pending.isEmpty || session.working)
                } else {
                    Button("Done") { model.closeImport() }.buttonStyle(.borderedProminent)
                }
            }
        }
    }

    private func reviewRow(_ text: String, done: Bool, open: @escaping () -> Void) -> some View {
        Button(action: open) {
            HStack(spacing: 8) {
                Image(systemName: done ? "checkmark" : "exclamationmark.circle")
                    .foregroundStyle(done ? PanelTheme.active : PanelTheme.attention).accessibilityHidden(true)
                Text(text).foregroundStyle(.primary)
                Spacer(minLength: 8)
                Text(done ? "Reviewed" : "Review").foregroundStyle(PanelTheme.accent)
                Image(systemName: "chevron.right").font(.caption.weight(.semibold)).foregroundStyle(PanelTheme.accent).accessibilityHidden(true)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("\(text), \(done ? "reviewed" : "needs review")")
    }
}

/// New / Same / Review per category. Favorites follow the sidebar's predicate, so a pin counts once.
private struct CountsTable: View {
    let plan: ConfigurationTransfer.Plan

    var body: some View {
        let profiles = plan.profiles.filter { !$0.file.isFavorite }, favorites = plan.profiles.filter(\.file.isFavorite)
        let rows: [(String, [ConfigurationTransfer.Outcome])] = [
            ("Accounts", plan.accounts.map(\.outcome)), ("Tracked tenants", plan.tenants.map(\.outcome)),
            ("Manual roles", plan.manualRoles.map(\.outcome)), ("Personal profiles", profiles.map(\.outcome)),
            ("Favorites", favorites.map(\.outcome)),
        ]
        Grid(alignment: .trailing, horizontalSpacing: 16, verticalSpacing: 8) {
            GridRow {
                Text("Configuration").gridColumnAlignment(.leading)
                Text("New"); Text("Same"); Text("Review")
            }
            .foregroundStyle(.secondary)
            Divider()
            ForEach(rows, id: \.0) { name, outcomes in
                let counts = [outcomes.count { $0 == .new }, outcomes.count { $0 == .same }, outcomes.count { $0 == .review }]
                GridRow {
                    Text(name).gridColumnAlignment(.leading)
                    ForEach(0..<3, id: \.self) { i in
                        Text(counts[i] == 0 ? "–" : "\(counts[i])").monospacedDigit()
                            .foregroundStyle(i == 2 && counts[i] > 0 ? PanelTheme.attention : .primary)
                    }
                }
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("\(name): \(counts[0]) new, \(counts[1]) same, \(counts[2]) to review")
            }
        }
    }
}

/// Every category opens to its items, with ids inline; what cannot be imported says why beside it.
private struct ImportDetails: View {
    @Environment(AppModel.self) private var model
    let plan: ConfigurationTransfer.Plan
    let file: ConfigurationFile
    let decisions: ConfigurationTransfer.Decisions

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            DisclosureGroup("Accounts") {
                ForEach(plan.accounts, id: \.file.homeAccountId) { item in
                    line(item.file.upn, "\(methodName(item.file.method)) · \(item.file.homeTenantId)", item.outcome, item.reason)
                }
            }
            DisclosureGroup("Tracked tenants") {
                ForEach(plan.tenants, id: \.file.tenantId.self) { item in
                    line(item.file.displayName, "\(item.file.tenantId) · \(upn(item.file.account))", item.outcome, item.reason)
                }
            }
            DisclosureGroup("Manual roles") {
                ForEach(Array(plan.manualRoles.enumerated()), id: \.offset) { _, item in
                    let text = model.importEntryText(RoleKey(identityId: item.file.key.account, tenantId: item.file.key.tenantId,
                                                             scope: item.file.key.scope), file: file)
                    line(item.file.displayName, text.detail, item.outcome, item.reason)
                }
            }
            DisclosureGroup("Profiles and favorites") {
                ForEach(plan.profiles, id: \.file.id) { item in
                    VStack(alignment: .leading, spacing: 2) {
                        line(item.file.name + (item.file.isFavorite ? " (favorite)" : ""), outcomeNote(item), item.outcome, item.reason)
                        ForEach(Array(item.entries.enumerated()), id: \.offset) { _, key in
                            let text = model.importEntryText(key, file: file)
                            Text("\(text.title) · \(text.detail)").font(.caption).foregroundStyle(.secondary)
                                .textSelection(.enabled).padding(.leading, 12)
                        }
                    }
                }
            }
            DisclosureGroup("Preferences") {
                Text("Notification privacy: " + (file.preferences.hideNotificationDetails.map { $0 ? "hide details" : "show details" } ?? "not in file"))
                    .font(.callout)
                Text("Personal default registration: " + (file.preferences.personalClientId.map { "\($0), proposed only, this device's default stays" } ?? "not in file"))
                    .font(.callout).textSelection(.enabled)
            }
        }
    }

    private func upn(_ account: String) -> String { file.accounts.first { $0.homeAccountId == account }?.upn ?? account }

    private func outcomeNote(_ item: ConfigurationTransfer.ProfileItem) -> String {
        switch decisions.profiles[item.file.id] {
        case .replace?: "Replaces \"\(item.conflict?.localName ?? "")\""
        case .saveAs(let name)?: "Saved as \"\(name)\""
        default: item.conflict == nil ? Plural.count(item.entries.count, "role") : "Existing profile kept"
        }
    }

    private func line(_ title: String, _ detail: String, _ outcome: ConfigurationTransfer.Outcome, _ reason: String?) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            HStack {
                Text(title).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 8)
                Text(label(outcome)).font(.caption).foregroundStyle(outcome == .blocked ? PanelTheme.danger : .secondary)
            }
            Text(detail).font(.caption).foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
            if let reason { Text(reason).font(.caption).foregroundStyle(PanelTheme.attention).fixedSize(horizontal: false, vertical: true) }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }

    private func label(_ outcome: ConfigurationTransfer.Outcome) -> String {
        switch outcome {
        case .new: "New"
        case .same: "Same"
        case .review: "Review"
        case .blocked: "Not imported"
        }
    }
}

func methodName(_ method: ConfigurationFile.Method) -> String {
    switch method {
    case .ownApp: "Default registration"
    case .pinnedApp: "Entra app registration"
    case .azureCLI: "Azure CLI"
    case .azurePowerShell: "Azure PowerShell"
    case .custom: "Other app · Browser sign-in"
    }
}

// MARK: Import: conflict, registration, pins

private struct ConflictView: View {
    @Environment(AppModel.self) private var model
    let fileId: String
    @State private var name = ""

    var body: some View {
        if let session = model.importSession, let plan = session.plan, let file = session.file,
           let item = plan.profiles.first(where: { $0.file.id == fileId }), let conflict = item.conflict {
            let choice = session.decisions.profiles[fileId] ?? .keep
            let refusal: String? = if case .saveAs = choice {
                ConfigurationTransfer.saveAsRefusal(name, plan: plan, destination: model.importDestination, decisions: session.decisions, for: fileId)
            } else { nil }
            TransferPageFrame(title: "Resolve profile conflict") {
                VStack(alignment: .leading, spacing: 4) {
                    Text(item.file.name).font(.headline)
                    Text(conflict.why).foregroundStyle(.secondary)
                }
                entries("On this device", conflict.localEntries, file: file)
                entries("From file", item.entries, file: file)
                Picker("Outcome", selection: Binding(get: { tag(choice) }, set: { select($0) })) {
                    Text("Keep existing profile").tag(0)
                    Text("Save as “\(conflict.suggestedName)”").tag(1)
                    if conflict.canReplace { Text("Replace existing profile").tag(2) }
                }
                .pickerStyle(.radioGroup)
                .labelsHidden()
                if case .saveAs = choice {
                    TextField("Profile name", text: $name)
                        .onChange(of: name) { _, value in model.importSession?.decisions.profiles[fileId] = .saveAs(value) }
                    if let refusal { Text(refusal).foregroundStyle(PanelTheme.danger) }
                }
                if !conflict.canReplace {
                    Text(conflict.why.hasPrefix("Your organization") ? "Published profiles can't be replaced." : "Replace is unavailable because the ID and the name match different profiles.")
                        .font(.callout).foregroundStyle(.secondary)
                }
            } footer: {
                Button("Cancel") { model.transferBack() }
                Button("Continue") { model.confirmImportReview("conflict:\(fileId)") }
                    .buttonStyle(.borderedProminent)
                    .disabled(refusal != nil)
            }
            .onAppear { if name.isEmpty { name = { if case .saveAs(let n) = choice { n } else { conflict.suggestedName } }() } }
        }
    }

    private func tag(_ choice: ConfigurationTransfer.Decisions.ProfileChoice) -> Int {
        switch choice { case .keep: 0; case .saveAs: 1; case .replace: 2 }
    }

    private func select(_ tag: Int) {
        model.importSession?.decisions.profiles[fileId] = tag == 1 ? .saveAs(name) : tag == 2 ? .replace : .keep
    }

    private func entries(_ title: String, _ keys: [RoleKey], file: ConfigurationFile) -> some View {
        Card {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(PanelTheme.accent)
            ForEach(Array(keys.enumerated()), id: \.offset) { _, key in
                let text = model.importEntryText(key, file: file)
                VStack(alignment: .leading, spacing: 1) {
                    Text(text.title).font(.body.weight(.semibold))
                    Text(text.detail).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .accessibilityElement(children: .combine)
            }
        }
    }
}

private struct RegistrationReviewView: View {
    @Environment(AppModel.self) private var model
    let accountId: String

    var body: some View {
        if let session = model.importSession, let item = session.plan?.accounts.first(where: { $0.file.homeAccountId == accountId }),
           let registration = item.registration {
            let choice = session.decisions.registrations[accountId] ?? .later
            TransferPageFrame(title: "Review app registration") {
                Text(intro(registration)).foregroundStyle(.secondary)
                Card {
                    Text(item.file.upn).font(.headline)
                    Text(registration.method == .ownApp ? "Proposed default registration" : methodName(registration.method)).foregroundStyle(.secondary)
                    Text("Application (client) ID").font(.callout).foregroundStyle(.secondary)
                    Text(registration.clientId).font(.body.monospaced()).textSelection(.enabled)
                    if let device = registration.deviceDefault {
                        Text("This device's default").font(.callout).foregroundStyle(.secondary)
                        Text(device).font(.body.monospaced()).textSelection(.enabled)
                    }
                }
                Text("Keep this account disconnected until you choose a sign-in method. You can do this after import.")
                    .foregroundStyle(.secondary)
                Picker("Registration", selection: Binding(get: { choice }, set: { model.importSession?.decisions.registrations[accountId] = $0 })) {
                    Text("Choose a method later").tag(ConfigurationTransfer.Decisions.RegistrationChoice.later)
                    Text("Use this client ID after import").tag(ConfigurationTransfer.Decisions.RegistrationChoice.keep)
                        .disabled(registration.keepRefusal != nil)
                    if registration.method == .ownApp, registration.deviceDefault != nil {
                        Text("Use this device's default registration").tag(ConfigurationTransfer.Decisions.RegistrationChoice.deviceDefault)
                    }
                }
                .pickerStyle(.radioGroup)
                .labelsHidden()
                if let refusal = registration.keepRefusal {
                    Label(refusal, systemImage: "lock").foregroundStyle(PanelTheme.attention)
                }
            } footer: {
                Button("Cancel") { model.transferBack() }
                Button("Return to review") { model.confirmImportReview("registration:\(accountId)") }.buttonStyle(.borderedProminent)
            }
        }
    }

    private func intro(_ registration: ConfigurationTransfer.Registration) -> String {
        switch registration.method {
        case .custom: "This account uses a custom application. Verify the client ID with your organization before using it."
        case .pinnedApp: "This account uses its own Entra app registration. Verify the client ID with your organization before using it."
        default: "The file proposes a personal default registration. This device's default stays as it is; you can use the proposed ID for this account only."
        }
    }
}

private struct PinsView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        if let session = model.importSession, let plan = session.plan {
            let candidates = plan.pinCandidates(session.decisions)
            let chosen = session.decisions.pins ?? Set(candidates.prefix(plan.pinCapacity))
            TransferPageFrame(title: "Choose pinned profiles") {
                Text("Quick access holds \(ProfilePins.limit) pinned profiles and has room for \(plan.pinCapacity) more. Choose which imported profiles to pin; the rest are imported without a pin. Your existing pins stay.")
                    .foregroundStyle(.secondary)
                Text("A favorite imported without a pin becomes a personal profile.").foregroundStyle(.secondary)
                ForEach(candidates, id: \.self) { id in
                    let name = plan.profiles.first { $0.file.id == id }.map { item -> String in
                        if case .saveAs(let n)? = session.decisions.profiles[id] { return n }
                        return item.file.name
                    } ?? id
                    Toggle(name, isOn: Binding(get: { chosen.contains(id) }, set: { on in
                        var next = chosen
                        if on { next.insert(id) } else { next.remove(id) }
                        model.importSession?.decisions.pins = next
                    }))
                    .disabled(!chosen.contains(id) && chosen.count >= plan.pinCapacity)
                }
            } footer: {
                Button("Cancel") { model.transferBack() }
                Button("Continue") {
                    model.importSession?.decisions.pins = chosen
                    model.confirmImportReview("pins")
                }
                .buttonStyle(.borderedProminent)
            }
        }
    }
}

// MARK: Import: result

private struct ImportResultView: View {
    @Environment(AppModel.self) private var model
    @State private var signingIn: String?

    var body: some View {
        if let session = model.importSession, let result = session.result {
            let accounts = session.addedAccounts.compactMap { model.identity($0) }
            TransferPageFrame(title: "Configuration imported") {
                Label("Your existing sessions are still connected.", systemImage: "checkmark").foregroundStyle(PanelTheme.active)
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(result.lines, id: \.self) { Text($0).foregroundStyle(.secondary) }
                }
                if !accounts.isEmpty {
                    Text("Connect your accounts").font(.headline).accessibilityAddTraits(.isHeader)
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach(accounts) { identity in
                            if identity.id != accounts.first?.id { Divider() }
                            accountRow(identity)
                        }
                    }
                    Label("Imported roles stay unavailable until the account, tenant and exact role scope are verified.", systemImage: "info.circle")
                        .foregroundStyle(.secondary)
                }
            } footer: {
                Button("Done") { model.closeImport() }.buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
            }
            .onAppear { AccessibilityNotification.Announcement("Configuration imported").post() }
        }
    }

    private func accountRow(_ identity: Identity) -> some View {
        let tenant = model.tenants(for: identity.id).first?.displayName
        let setup = identity.state == .setupRequired
        return HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 1) {
                Text(identity.upn).font(.body.weight(.semibold))
                Text([tenant, identity.isConnected ? "Connected" : setup ? "Choose a sign-in method" : identity.signInMethod.displayName]
                        .compactMap { $0 }.joined(separator: " · "))
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            if signingIn == identity.id { ProgressView().controlSize(.small) }
            if !identity.isConnected {
                Button(setup ? "Set up" : "Sign in") {
                    if setup {
                        model.openAccountPage(.registration(identity.id))
                    } else {
                        signingIn = identity.id
                        Task { await model.retrySignIn(identity); signingIn = nil }
                    }
                }
                .disabled(signingIn != nil)
                .accessibilityLabel("\(setup ? "Set up" : "Sign in"), \(identity.upn)")
            }
        }
        .padding(.vertical, 8)
    }
}

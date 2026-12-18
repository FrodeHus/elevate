import SwiftUI
import AppKit
import ServiceManagement
import ElevateCore

/// MenuBarExtra has no API to open its window, so this clicks the status item's button.
enum PanelOpener {
    @MainActor static func open() {
        func button(in view: NSView?) -> NSStatusBarButton? {
            guard let view else { return nil }
            return view as? NSStatusBarButton ?? view.subviews.lazy.compactMap { button(in: $0) }.first
        }
        NSApp.windows.lazy.compactMap { button(in: $0.contentView) }.first?.performClick(nil)
    }
}

/// Settings' own navigation, in place of the panel's sidebar while Settings is open. The panel's
/// minimum width keeps this beside the page, so there is no separate category-list layout.
struct SettingsSidebar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            SidebarBrand()
            SidebarRowButton(accessibilityLabel: "Back to roles", action: { model.closeSettings() }) {
                Image(systemName: "chevron.left").frame(width: 14)
                Text("Back to roles")
            }
            Text("Settings").font(.caption.weight(.semibold)).textCase(.uppercase).foregroundStyle(.secondary)
                .padding(.horizontal, 8).padding(.top, 16).padding(.bottom, 4)
                .accessibilityAddTraits(.isHeader)
            ForEach(model.settingsSections) { section in
                SidebarRowButton(selected: model.shownSettingsSection == section, grows: true,
                                 accessibilityLabel: section.rawValue, action: { model.openSettings(section) }) {
                    Image(systemName: section.symbol).frame(width: 14)
                    Text(section.rawValue).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 8)
        .frame(maxHeight: .infinity)
        .background(PanelTheme.sidebar)
    }
}

/// The settings page on screen: one scrollable area per section.
struct SettingsView: View {
    @Environment(AppModel.self) private var model
    /// Held here so the search is still there after a trip to Discover tenants.
    @State private var accountQuery = ""

    var body: some View {
        Group {
            switch model.shownSettingsSection {
            case .general where model.transferPage != nil: TransferView()
            case .general where model.resetReview != nil: ResetReviewView()
            case .general: GeneralSettings()
            // An account's page opened meanwhile sits over Add account; backing out of it returns there.
            case .accounts where model.addAccountDraft != nil && model.shownAccountPage == nil: AddAccountView()
            case .accounts:
                switch model.shownAccountPage {
                case .discover(let id): DiscoverTenantsView(identityId: id) { model.closeAccountPage() }.id(id)
                case .addTenant(let id): AddTenantView(identityId: id) { model.closeAccountPage() }.id(id)
                case .registration(let id): ChangeRegistrationView(identityId: id).id(id)
                case nil: AccountSettings(query: $accountQuery)
                }
            case .registration: RegistrationSettings()
            case .shortcut: ShortcutSettings()
            case .organization: Form { ManagedSection() }.formStyle(.grouped)
            case .about: AboutSettings()
            }
        }
        .panelFormBackground()
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(PanelTheme.surface)
    }
}

extension AppModel {
    /// The section to draw: Organization falls back to General once the policy is gone.
    var shownSettingsSection: SettingsSection {
        settingsSections.contains(settingsSection) ? settingsSection : .general
    }

    /// How the default registration reads in one or two words.
    var defaultRegistrationName: String {
        if usesSharedApp { return "Shared Elevate app" }
        return settings.clientId.isEmpty ? "Not set" : "Custom registration"
    }
}

/// A search box in the panel's own style.
struct SettingsSearchField: View {
    let prompt: String
    @Binding var text: String

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
            TextField(prompt, text: $text).textFieldStyle(.plain)
            if !text.isEmpty {
                Button { text = "" } label: { Image(systemName: "xmark.circle.fill") }
                    .buttonStyle(.plain).foregroundStyle(.secondary).accessibilityLabel("Clear search")
            }
        }
        .padding(.horizontal, 9).padding(.vertical, 6)
        .fieldChrome()
    }
}

// MARK: General

/// Theme, and for Neumorphism its own Appearance. Applied at once, on this Mac only.
private struct ThemeSection: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        let theme = settings.theme
        Section("Appearance") {
            Picker("Theme", selection: $settings.theme) {
                ForEach(ElevateTheme.allCases) { Text($0.label).tag($0) }
            }
            .pickerStyle(.menu)
            Text(theme.summary).font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            if theme.isCustom {
                LabeledContent("Appearance") {
                    SegmentedChoice(title: "\(theme.label) appearance", selection: $settings.neumorphismAppearance,
                                    options: ThemeAppearance.allCases.map { ($0, $0.label) })
                }
            }
        }
    }
}

private struct GeneralSettings: View {
    @Environment(AppModel.self) private var model
    /// Mirror of the real login-item state, so the toggle can flip back when registering fails.
    @State private var launchAtLogin = false
    @State private var launchAtLoginStatus: SMAppService.Status = .notRegistered
    @State private var checkingUpdates = false

    var body: some View {
        Form {
            ThemeSection()
            Section("Startup") {
                // An explicit setter, not `$launchAtLogin`: mirroring the system state in
                // `onAppear` must not look like the user flipping the switch.
                Toggle("Launch at login", isOn: Binding(get: { launchAtLogin }, set: { setLaunchAtLogin($0) }))
                if let launchError = model.launchAtLoginError {
                    Text(launchError).font(.caption).foregroundStyle(PanelTheme.danger)
                } else if launchAtLoginStatus == .requiresApproval {
                    Text("Approve in System Settings → General → Login Items")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            Section("Notifications") {
                Toggle(isOn: Binding(get: { model.settings.hideNotificationDetails }, set: { model.setHideNotificationDetails($0) })) {
                    Text("Hide notification details")
                    Text("Alerts say only that access is expiring or that something changed, with no role, tenant or account names and no Extend button. Clicking one still opens Elevate.")
                }
                if model.notificationsDenied {
                    Text("Notifications are off for Elevate, so expiry alerts do not appear. Expiry times still show in the panel.")
                        .font(.caption).foregroundStyle(PanelTheme.attention)
                    Button("Open Notification Settings") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension?id=\(AppSettings.bundleId)")!)
                    }
                }
            }
            .task { await model.recheckNotificationPermission() }
            .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
                Task { await model.recheckNotificationPermission() }
            }
            Section("Updates") {
                LabeledContent {
                    if BuildInfo.isAppStore {
                        Text("Updated through the App Store").font(.caption).foregroundStyle(.secondary)
                    } else if model.settings.updateCheckDisabled {
                        Text("Updates are managed by your organization").font(.caption).foregroundStyle(.secondary)
                    } else {
                        HStack {
                            if checkingUpdates { ProgressView().controlSize(.small) }
                            Button("Check for updates") { checkForUpdates() }.disabled(checkingUpdates)
                        }
                    }
                } label: {
                    Text("Elevate \(BuildInfo.version)")
                    Text("Current version")
                }
                if !BuildInfo.isAppStore, let message = model.updateCheckMessage {
                    Text(message).font(.caption).foregroundStyle(.secondary)
                }
                Link("Release notes", destination: DocsLinks.releases).font(.callout)
            }
            Section("Quick links") {
                jump(.accounts, Plural.count(model.identities.count, "account"))
                jump(.registration, model.settings.isClientIdManaged ? "Managed" : model.defaultRegistrationName)
                jump(.shortcut, model.settings.hotKey?.display ?? "Not set")
            }
            if !model.managed.isEmpty {
                Section {
                    jump(.organization, "")
                } footer: {
                    Text("Your organization manages some settings.")
                }
            }
            DataRecoverySection()
        }
        .formStyle(.grouped)
        .onAppear {
            launchAtLoginStatus = model.launchAtLoginStatus
            launchAtLogin = launchAtLoginStatus == .enabled
        }
    }

    private func jump(_ section: SettingsSection, _ value: String) -> some View {
        Button { model.openSettings(section) } label: {
            HStack {
                Text(section.rawValue)
                Spacer()
                Text(value).foregroundStyle(.secondary)
                Image(systemName: "chevron.right").font(.caption).foregroundStyle(.tertiary)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(value.isEmpty ? section.rawValue : "\(section.rawValue), \(value)")
    }

    /// Registers or unregisters the login item, putting the toggle back if the system refuses.
    private func setLaunchAtLogin(_ on: Bool) {
        do {
            try model.setLaunchAtLogin(on)
        } catch {
            launchAtLogin = !on
        }
        launchAtLoginStatus = model.launchAtLoginStatus
        // `.requiresApproval` means the registration is recorded but switched off by the user;
        // show the toggle as on so the caption explains what is still needed.
        launchAtLogin = launchAtLoginStatus == .enabled || launchAtLoginStatus == .requiresApproval
    }

    private func checkForUpdates() {
        checkingUpdates = true
        Task {
            await model.checkForUpdates(force: true)
            checkingUpdates = false
        }
    }
}

// MARK: Accounts

private struct AccountSettings: View {
    @Environment(AppModel.self) private var model
    @Binding var query: String

    var body: some View {
        let accounts = model.settingsAccounts(matching: query)
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 8) {
                    SettingsSearchField(prompt: "Search accounts or tenants", text: $query)
                    Button("Add account…") { model.openAddAccount() }
                    .panelProminent()
                }
                if !model.isOnline {
                    Label("Offline · showing what was last read", systemImage: "wifi.slash")
                        .font(.callout).foregroundStyle(.secondary)
                }
                ForEach(accounts, id: \.identity.id) { AccountCard(identity: $0.identity, tenants: $0.tenants) }
                if accounts.isEmpty {
                    Text(model.identities.isEmpty ? "No accounts yet. Add an account to see its tenants and roles."
                         : "No matches. Try another search.")
                        .font(.callout).foregroundStyle(.secondary)
                }
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

/// One account with its own state, sign-in and tenants: nothing here speaks for another account.
private struct AccountCard: View {
    @Environment(AppModel.self) private var model
    let identity: Identity
    /// The tenants to list: all of them, or the ones the search matched.
    let tenants: [TenantContext]
    @State private var signingIn = false

    private var registration: String {
        switch identity.signInMethod {
        case .ownApp: "Default registration"
        case .pinnedApp: "Account-specific registration"
        default: identity.signInMethod.displayName
        }
    }

    var body: some View {
        let needsSignIn = model.needsSignIn(identity.id)
        let allowed = model.isMethodAllowed(identity.signInMethod)
        let all = model.tenants(for: identity.id)
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(identity.upn).font(.body.weight(.semibold)).fixedSize(horizontal: false, vertical: true)
                    Text("\(registration) · \(Plural.count(all.count, "tenant"))")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 8)
                if model.isAccountLoading(identity.id) {
                    ProgressView().controlSize(.small).accessibilityLabel("Refreshing \(identity.upn)")
                }
                Menu("Manage") {
                    Button(identity.signInMethod.isOwnApp ? "Change app registration…" : "Upgrade to Entra app registration…") {
                        model.openRegistrationChange(identity.id)
                    }
                    .disabled(!model.canChangeRegistration(for: identity) || model.isAccountBusy(identity.id))
                    Divider()
                    Button("Sign out…", role: .destructive) { model.signOutRequest = identity.id }
                }
                .fixedSize()
                .accessibilityLabel("Manage \(identity.upn)")
            }
            .padding(12)
            if needsSignIn || !allowed {
                Divider()
                HStack(spacing: 8) {
                    Image(systemName: "exclamationmark.triangle").foregroundStyle(PanelTheme.attention).accessibilityHidden(true)
                    Text(!allowed ? AppModel.disallowedMethodCaption
                         : identity.state == .setupRequired ? "Imported. Choose a sign-in method to connect this account."
                         : identity.state == .disconnected ? "Imported. Sign in to confirm this account."
                         : "Sign in again to use this account.")
                        .font(.callout).fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 8)
                    if signingIn { ProgressView().controlSize(.small) }
                    if identity.state == .setupRequired {
                        Button("Set up") { model.openRegistrationChange(identity.id) }
                            .accessibilityLabel("Set up, \(identity.upn)")
                    } else if needsSignIn && allowed {
                        Button("Sign in") { signIn() }.disabled(signingIn)
                            .accessibilityLabel("Sign in, \(identity.upn)")
                    }
                }
                .padding(.horizontal, 12).padding(.vertical, 8)
                .background(PanelTheme.attention.opacity(0.12))
            }
            ForEach(tenants) { tenant in
                Divider()
                AccountTenantRow(tenant: tenant, account: identity.upn,
                                 showsId: all.count { $0.displayName == tenant.displayName } > 1)
            }
            Divider()
            HStack(spacing: 8) {
                Button("Discover tenants…") { model.accountPage = .discover(identity.id) }
                Button("Add tenant…") { model.accountPage = .addTenant(identity.id) }
            }
            .padding(12)
            .disabled(needsSignIn)
        }
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(PanelTheme.divider))
    }


    private func signIn() {
        guard !signingIn else { return }
        signingIn = true
        Task {
            await model.retrySignIn(identity)
            signingIn = false
        }
    }
}

private struct AccountTenantRow: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext
    let account: String
    /// Two tenants of the account share this name: the id tells them apart.
    let showsId: Bool
    @State private var confirmRemove = false

    var body: some View {
        let error = model.tenantErrors[tenant.id] ?? tenant.lastDiscoveryError
        HStack(spacing: 8) {
            TenantMonogram(name: tenant.displayName, tenantId: tenant.tenantId, size: 22, logo: tenant.logoURL, darkLogo: tenant.darkLogoURL)
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    Text(tenant.displayName).fixedSize(horizontal: false, vertical: true)
                    if tenant.source == .home { PanelPill(text: "Home") }
                    if model.isPinnedTenant(tenant.id) { PanelPill(text: "Pinned") }
                }
                if showsId {
                    Text(tenant.tenantId).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled)
                }
                if let error {
                    Label("Could not be read · showing what was last read. \(error)", systemImage: "exclamationmark.triangle")
                        .font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 8)
            Menu { TenantMenuItems(tenant: tenant, confirmRemove: $confirmRemove) } label: { Image(systemName: "ellipsis") }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                .accessibilityLabel("Actions for \(tenant.displayName), \(account)")
        }
        .padding(.horizontal, 12).padding(.vertical, 8)
        .frame(minHeight: 36)
        .removeTenantConfirmation(tenant, isPresented: $confirmRemove)
    }
}

// MARK: App registration

/// The default registration: what is saved, and a draft that changes nothing until
/// Change registration is pressed. Leaving the page drops the draft.
private struct RegistrationSettings: View {
    @Environment(AppModel.self) private var model
    @State private var draft = ""
    @State private var error: String?
    @State private var saved = false
    /// The form reappears after the shared-app page; the draft must survive that.
    @State private var loaded = false

    private var trimmed: String { draft.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var isValid: Bool { AppSettings.isValidClientId(trimmed) }
    private var isChanged: Bool {
        SignInMethod.normalizedClientId(trimmed) != SignInMethod.normalizedClientId(model.settings.clientId)
    }
    private var redirect: String { model.ownAppViaLoopback ? "http://localhost" : AppSettings.redirectUri }

    var body: some View {
        if model.reviewingSharedApp { sharedAppReview } else { form }
    }

    /// A page of its own, not a native dialog: one opened from the menu bar panel takes key
    /// status and the panel closes under it (see InlineConfirm.swift).
    private var sharedAppReview: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) { SharedAppDisclosure() }.padding(16)
            }
            Divider()
            HStack {
                Spacer()
                Button("Cancel") { model.reviewingSharedApp = false }
                // Accepting only fills the field: the change still goes through the review there.
                Button(SharedAppConsent.confirmLabel) {
                    draft = AppSettings.sharedClientId
                    model.reviewingSharedApp = false
                }
                .panelProminent()
            }
            .padding(12)
        }
    }

    private var form: some View {
        let affected = model.defaultRegistrationAccounts
        return Form {
            Section {
                LabeledContent {
                    if model.usesSharedApp { PanelPill(text: "No SLA") }
                } label: {
                    Text(model.defaultRegistrationName)
                    if !model.settings.clientId.isEmpty {
                        Text(model.settings.clientId).font(.caption.monospaced()).textSelection(.enabled)
                    }
                }
                if model.settings.isClientIdManaged {
                    Label("Managed by your organization", systemImage: "building.2")
                        .font(.callout).foregroundStyle(.secondary)
                    Text("\(model.branding?.organizationName ?? "Your organization") set this registration. It cannot be changed here, and accounts cannot use a registration of their own.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                if model.usesSharedApp, let consent = model.sharedAppAdminConsentURL() {
                    Button("Grant admin consent…") { NSWorkspace.shared.open(consent) }
                }
            } header: {
                Text("Current default")
            } footer: {
                Text("Used by accounts that sign in with the Elevate app registration.")
            }
            if !model.settings.isClientIdManaged {
                Section("Change default") {
                    // Stacked: a GUID does not fit beside its label at the panel's narrower widths.
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Application (client) ID")
                        TextField("Application (client) ID", text: Binding(get: { draft }, set: { draft = AppSettings.pastedClientId($0) }), prompt: Text("00000000-0000-0000-0000-000000000000"))
                            .labelsHidden().textFieldStyle(.roundedBorder).font(.body.monospaced())
                    }
                    if !trimmed.isEmpty, !isValid {
                        Text("Enter the application (client) ID as a GUID").font(.caption).foregroundStyle(PanelTheme.attention)
                    }
                    if !model.usesSharedApp {
                        Button(SharedAppConsent.quickStartLabel) { model.reviewingSharedApp = true }
                    }
                    DisclosureGroup("Setup requirements") { requirements }
                    if isValid && isChanged { review(affected) }
                    if let error { Text(error).font(.caption).foregroundStyle(PanelTheme.danger).textSelection(.enabled) }
                    else if isValid && isChanged && model.isRequestInFlight {
                        Text(AppModel.requestInFlightNotice).font(.caption).foregroundStyle(.secondary)
                    }
                    else if saved && !isChanged { Text("Saved.").font(.caption).foregroundStyle(.secondary) }
                    HStack {
                        Spacer()
                        Button("Cancel") { reset() }.disabled(!isChanged)
                        Button("Change registration") { apply(reviewed: affected) }
                            .panelProminent()
                            .disabled(!isValid || !isChanged || model.isRequestInFlight)
                    }
                }
            }
        }
        .formStyle(.grouped)
        .onAppear { if !loaded { draft = model.settings.clientId; loaded = true } }
        .onChange(of: draft) { error = nil }
    }

    @ViewBuilder private var requirements: some View {
        LabeledContent("Redirect URI") {
            HStack {
                Text(redirect).textSelection(.enabled).font(.caption.monospaced())
                Button {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(redirect, forType: .string)
                } label: { Image(systemName: "doc.on.doc") }
                    .buttonStyle(.borderless).accessibilityLabel("Copy redirect URI")
            }
        }
        Group {
            if model.ownAppViaLoopback {
                Text("This unsigned build signs in through the browser (loopback), so register http://localhost under the Mobile and desktop applications platform instead of the msauth.… URI, and add the Graph PIM permissions listed in the app registration guide. A signed build uses the msauth.\(AppSettings.bundleId)://auth redirect under the iOS/macOS platform; registering both is harmless.")
            } else {
                Text("Register the redirect URI under the iOS/macOS platform with bundle ID \(AppSettings.bundleId) and add the Graph PIM permissions listed in the app registration guide. The shared Elevate app already lists it.")
            }
        }
        .font(.caption).foregroundStyle(.secondary)
        DocsLinksRow()
    }

    /// Who the change signs out, by sign-in name, before anything is committed.
    private func review(_ affected: [Identity]) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(affected.isEmpty ? "No account needs to sign in again"
                 : "\(Plural.count(affected.count, "account")) will need to sign in again")
                .font(.callout.weight(.semibold))
            ForEach(affected) { Text($0.upn).font(.callout).textSelection(.enabled) }
            Text("Tenants, roles and profiles are kept. Accounts with their own registration and Azure CLI or Azure PowerShell sign-ins are unaffected.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(PanelTheme.attention.opacity(0.12), in: RoundedRectangle(cornerRadius: 8))
        .accessibilityElement(children: .combine)
    }

    private func reset() {
        draft = model.settings.clientId
        error = nil
    }

    private func apply(reviewed: [Identity]) {
        do {
            guard try model.changeDefaultRegistration(to: draft, reviewed: reviewed.map(\.id)) else {
                error = "The accounts this affects changed. Check the list and press Change registration again."
                return
            }
            draft = model.settings.clientId
            saved = true
            // The accounts that must sign in again are one page away, each with its own button.
            if !reviewed.isEmpty { model.openSettings(.accounts) }
        } catch {
            self.error = (error as? PIMError)?.userMessage ?? error.localizedDescription
        }
    }
}

// MARK: Shortcut

private struct ShortcutSettings: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let target = model.settings.hotKeyProfileId
        let exists = target.map { id in model.profiles.contains { $0.id == id } } ?? true
        Form {
            Section {
                Picker("Runs profile", selection: Binding(get: { exists ? target : nil }, set: { set(profile: $0) })) {
                    Text("None").tag(UUID?.none)
                    ForEach(model.profiles) { profile in
                        Text(profile.name).tag(UUID?.some(profile.id))
                    }
                }
                if !exists {
                    Text("The profile this shortcut ran no longer exists. Choose another profile.")
                        .font(.caption).foregroundStyle(PanelTheme.attention)
                }
                LabeledContent("Key combination") {
                    HStack {
                        HotKeyRecorder(binding: Binding(get: { model.settings.hotKey }, set: { set(key: $0) }))
                        if model.settings.hotKey != nil {
                            Button("Clear") { set(key: nil) }
                        }
                    }
                }
                if let hotKeyError = model.hotKeyError {
                    Text(hotKeyError).font(.caption).foregroundStyle(PanelTheme.danger)
                }
            } header: {
                Text("Global shortcut")
            } footer: {
                Text("Runs the profile like Option-clicking its sidebar button; opens the run window if input is needed.")
            }
        }
        .formStyle(.grouped)
    }

    private func set(profile: UUID?) {
        model.settings.hotKeyProfileId = profile
        model.applyHotKey()
    }

    private func set(key: HotKeyBinding?) {
        model.settings.hotKey = key
        model.applyHotKey()
    }
}

// MARK: About & support

private struct AboutSettings: View {
    @Environment(AppModel.self) private var model
    @State private var copiedDiagnostics = false

    var body: some View {
        Form {
            // The company mark lives here only: the HIG keeps logos out of the working UI.
            // In the section's footer: a grouped form draws a card behind any row.
            Section {
                // Which transport the own-app registration uses is the one thing the signing
                // state changes for the user, so say it right where the signing state is shown.
                LabeledContent("Version") {
                    Text("\(BuildInfo.version) (\(BuildInfo.build)) · \(BuildInfo.signingDescription)\(model.ownAppViaLoopback ? " · via loopback" : "")")
                        .textSelection(.enabled)
                }
                Text("Elevate is made by Frode Hus at Reothor Labs and released under the MIT License.")
                    .font(.caption).foregroundStyle(.secondary)
                DocsLinksRow()
                AboutLinksRow()
            } header: {
                Text("Elevate \(BuildInfo.version)")
            } footer: {
                Image("ReothorLabs")
                    .resizable().scaledToFit()
                    .frame(height: 28)
                    .frame(maxWidth: .infinity)
                    .accessibilityLabel("Reothor Labs")
            }
            Section("Diagnostics") {
                Text("The report lists your accounts, tenants and profiles by name and ID, and recent errors. It never holds tokens or client secrets. It is copied to the clipboard only and nothing is sent: review it before you share it.")
                    .font(.caption).foregroundStyle(.secondary)
                LabeledContent("Diagnostic report") {
                    HStack {
                        if copiedDiagnostics { Text("Copied").font(.caption).foregroundStyle(.secondary) }
                        Button("Copy diagnostics") { copyDiagnostics() }
                    }
                }
            }
        }
        .formStyle(.grouped)
    }

    private func copyDiagnostics() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(model.diagnosticsText(), forType: .string)
        copiedDiagnostics = true
        Task {
            try? await Task.sleep(for: .seconds(3))
            copiedDiagnostics = false
        }
    }
}

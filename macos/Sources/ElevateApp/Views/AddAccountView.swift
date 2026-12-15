import SwiftUI
import ElevateCore

/// Signs a new account in. Leads with the registration configured in Settings; the permitted
/// alternatives sit behind "Other sign-in options" as further pages of the same window. Which
/// pages exist and where the dialog opens is `AddAccountRoutes`, read live from the model.
struct AddAccountView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss

    /// The page shown, or nil for wherever the routes open.
    @State private var screen: AddAccountScreen?
    // Kept apart so an id typed for one kind of registration never reaches the other.
    @State private var customClientId = ""
    @State private var pinnedClientId = ""
    @State private var showSetup = false
    @State private var error: String?
    /// The method whose sign-in an administrator has yet to approve: shown apart from other failures.
    @State private var consentNeeded: SignInMethod?
    @State private var working = false
    @FocusState private var focus: AddAccountScreen?

    init() {}

    /// Opens on `screen`. Used by previews and the offscreen visual-check test, since `@State`
    /// cannot otherwise be set from outside.
    init(screen: AddAccountScreen) { _screen = State(initialValue: screen) }

    /// Opens on the default page showing consent is needed for `method`; for the guide pictures.
    init(consentNeeded method: SignInMethod) {
        _screen = State(initialValue: .defaultSignIn)
        _consentNeeded = State(initialValue: method)
    }

    /// Opens on the "Custom Elevate registration" page; kept for the visual-check harness.
    init(startWithDifferentRegistration: Bool) {
        _screen = State(initialValue: startWithDifferentRegistration ? .pinned : nil)
    }

    private var routes: AddAccountRoutes { model.addAccountRoutes }
    private var current: AddAccountScreen { screen ?? routes.initial() }

    /// The method the current page signs in with, or nil on a page that only navigates.
    private var method: SignInMethod? {
        switch current {
        case .defaultSignIn: .ownApp
        case .azureCLI: .azureCLI
        case .azurePowerShell: .azurePowerShell
        case .pinned: .pinned(pinnedClientId)
        case .custom: .custom(clientId: customClientId.trimmingCharacters(in: .whitespacesAndNewlines))
        case .options, .sharedApp, .blocked: nil
        }
    }
    private var canSubmit: Bool { !working && (method.map(model.isAvailable) ?? false) }

    var body: some View {
        VStack(spacing: 0) {
            // The page scrolls at large text sizes; the footer below stays reachable.
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    header
                    // Above the page, where it cannot be missed: the sign-in did not fail, it waits on someone.
                    if let consentNeeded { consentNote(consentNeeded) }
                    page
                    if consentNeeded == nil, let error {
                        Label(error, systemImage: "exclamationmark.triangle")
                            .font(.callout).foregroundStyle(PanelTheme.danger).textSelection(.enabled)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .padding(24)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            footer.padding(.horizontal, 24).padding(.vertical, 12)
        }
        // One footprint for every page, so the window does not resize between steps.
        .frame(width: 460, height: 540)
        .navigationTitle("Add account")
        .onAppear {
            customClientId = model.rememberedCustomClientId
            pinnedClientId = model.rememberedPinnedClientId
            focus = current
        }
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 28, height: 28)
                    .accessibilityHidden(true)
                Text("Elevate").font(.title2.weight(.semibold))
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(current.title).font(.title.weight(.bold)).accessibilityAddTraits(.isHeader)
                if !current.subtitle.isEmpty {
                    Text(current.subtitle).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    @ViewBuilder private var page: some View {
        switch current {
        case .defaultSignIn: defaultPage
        case .options: optionsPage
        case .sharedApp: sharedAppPage
        case .azureCLI, .azurePowerShell: toolPage
        case .pinned: pinnedPage
        case .custom: customPage
        case .blocked: blockedPage
        }
    }

    // MARK: Pages

    @ViewBuilder private var defaultPage: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Text(registrationName).font(.headline)
                if model.usesSharedApp {
                    Text("Recommended").font(.caption.weight(.medium)).foregroundStyle(PanelTheme.accent)
                        .padding(.horizontal, 8).padding(.vertical, 2)
                        .background(PanelTheme.selected, in: RoundedRectangle(cornerRadius: 6))
                }
            }
            // What this kind of registration supports, not what the tenant has granted.
            ForEach(["Entra directory roles", "Azure resource roles", "Group memberships"], id: \.self) { feature in
                Label(feature, systemImage: "checkmark").labelStyle(SupportedFeature())
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(PanelTheme.border))
        .accessibilityElement(children: .combine)

        Label(model.usesSharedApp
              ? "Requires admin consent in each tenant. The shared app is a convenience with no SLA."
              : "Requires admin consent in each tenant.",
              systemImage: "info.circle")
            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)

        Button { submit() } label: {
            HStack(spacing: 8) {
                MicrosoftMark()
                Text("Sign in with Microsoft").fontWeight(.semibold)
            }
            .frame(maxWidth: .infinity)
        }
        .buttonStyle(.borderedProminent).controlSize(.large)
        .keyboardShortcut(.defaultAction)
        .disabled(!canSubmit)
        .focused($focus, equals: .defaultSignIn)

        if routes.showsOptionsLink {
            Button { go(.options) } label: {
                HStack {
                    Text("Other sign-in options")
                    Spacer()
                    Image(systemName: "chevron.right").foregroundStyle(.secondary).accessibilityHidden(true)
                }
                .frame(minHeight: 28).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(working)
        }
    }

    /// The real registration behind the default route; the shared-app wording only when it is one.
    private var registrationName: String {
        if model.usesSharedApp { return "Shared Elevate app" }
        if model.settings.isClientIdManaged { return "Your organization's Elevate app" }
        return "Elevate app registration (\(model.settingsRegistrationLabel))"
    }

    @ViewBuilder private var optionsPage: some View {
        VStack(spacing: 0) {
            ForEach(Array(routes.alternatives.enumerated()), id: \.element) { index, option in
                if index > 0 { Divider().padding(.horizontal, 12) }
                // The whole row is the button; Return on it only navigates.
                Button { go(option) } label: {
                    HStack(spacing: 12) {
                        Image(systemName: Self.symbol(for: option)).font(.title2).foregroundStyle(PanelTheme.accent)
                            .frame(width: 32).accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(option.title).font(.headline)
                            Text(option.subtitle).font(.callout).foregroundStyle(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                        Spacer()
                        Image(systemName: "chevron.right").foregroundStyle(.secondary).accessibilityHidden(true)
                    }
                    .padding(12).frame(minHeight: 48).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .focused($focus, equals: option)
            }
        }
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(PanelTheme.border))

        if routes.settingsCanHelp { settingsHint }
    }

    private static func symbol(for screen: AddAccountScreen) -> String {
        switch screen {
        case .azureCLI: "terminal"
        case .azurePowerShell: "greaterthan.square"
        case .pinned: "key"
        case .sharedApp: "person.2"
        default: "macwindow"
        }
    }

    /// States what the tool's client can do in Elevate today, before the sign-in.
    @ViewBuilder private var toolPage: some View {
        if let summary = method?.limitationSummary {
            Label(summary, systemImage: "info.circle")
                .fixedSize(horizontal: false, vertical: true)
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
                .overlay(RoundedRectangle(cornerRadius: 8).stroke(PanelTheme.border))
        }
    }

    /// The shared app's full disclosure; accepting it is the only thing that changes the registration.
    @ViewBuilder private var sharedAppPage: some View {
        Label {
            VStack(alignment: .leading, spacing: 4) {
                Text("No service guarantee").font(.headline)
                Text(SharedAppConsent.message).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        } icon: {
            Image(systemName: "exclamationmark.triangle").foregroundStyle(PanelTheme.attention)
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(PanelTheme.border))
        Link("App registration guide", destination: DocsLinks.appRegistration).font(.callout)
        if routes.settingsCanHelp { settingsHint }
    }

    @ViewBuilder private var pinnedPage: some View {
        clientIdField($pinnedClientId, screen: .pinned)
        Label(model.matchesSettingsClientId(pinnedClientId)
              ? "Matches the registration in Settings; this account keeps this ID even if Settings changes."
              : "This account keeps its own client ID even if the default changes.",
              systemImage: "info.circle")
            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        DisclosureGroup("View setup requirements", isExpanded: $showSetup) {
            Text(model.ownAppViaLoopback
                 ? "Needs the same setup as the Elevate app: http://localhost under Mobile and desktop applications on this unsigned build, the Graph PIM scopes, and admin consent."
                 : "Needs the same setup as the Elevate app: redirect \(AppSettings.redirectUri) under Mobile and desktop applications, the Graph PIM scopes, and admin consent.")
                .font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true).padding(.top, 4)
        }
        Label("Admin consent is required in each tenant.", systemImage: "shield")
            .font(.callout).foregroundStyle(.secondary)
    }

    @ViewBuilder private var customPage: some View {
        clientIdField($customClientId, screen: .custom)
        DisclosureGroup("View setup requirements", isExpanded: $showSetup) {
            Text("The registration needs http://localhost as a redirect URI under the Mobile and desktop applications platform (no secret is used; the \"Allow public client flows\" toggle is not required). Elevate reads the granted scopes after sign-in: if RoleAssignmentSchedule.ReadWrite.Directory is missing, the account is marked as supporting Azure resource roles only; those need only ARM user_impersonation.")
                .font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true).padding(.top, 4)
        }
    }

    @ViewBuilder
    private func clientIdField(_ text: Binding<String>, screen: AddAccountScreen) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Application (client) ID").font(.headline)
            // No prefilled sample: only an id the user typed here before.
            TextField("Application (client) ID", text: text)
                .textFieldStyle(.roundedBorder).font(.body.monospaced()).labelsHidden()
                .focused($focus, equals: screen)
                .disabled(working)
                .onSubmit { submit() }
            if !text.wrappedValue.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
               !AppSettings.isValidClientId(text.wrappedValue.trimmingCharacters(in: .whitespacesAndNewlines)) {
                Label("Enter the application (client) ID as a GUID", systemImage: "exclamationmark.circle")
                    .font(.callout).foregroundStyle(PanelTheme.attention)
            }
        }
    }

    @ViewBuilder private var blockedPage: some View {
        if routes.settingsCanHelp {
            settingsHint
        } else {
            Label(AppModel.disallowedMethodNotice, systemImage: "building.2")
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private var settingsHint: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("No Elevate app registration is configured. Set a client ID in Settings to sign in with it.",
                  systemImage: "info.circle")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Button("Open Settings") {
                model.openSettings(.registration)
                dismiss()
            }
        }
    }

    /// An administrator must approve the registration first. Opening the page does not prove it was
    /// approved, so the user signs in again once they hear back.
    private func consentNote(_ method: SignInMethod) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("Admin consent needed", systemImage: "shield").font(.headline)
            Text("An administrator in your organization must approve this app (\(method == .ownApp ? registrationName : method.detailedName)) before you can sign in. After they confirm, try again.")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack {
                if let url = model.signInConsentURL(for: method) {
                    Link("Admin consent page", destination: url)
                }
                Spacer()
                Button("Try again") { submit() }.disabled(!canSubmit)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(PanelTheme.border))
    }

    // MARK: Footer

    private var footer: some View {
        HStack {
            if let back = routes.back(from: current) {
                Button("Back") { go(back, restoring: current) }.disabled(working)
            }
            if working { ProgressView().controlSize(.small).accessibilityLabel("Signing in") }
            Spacer()
            if current == .blocked {
                Button("Close") { dismiss() }.keyboardShortcut(.cancelAction)
            } else {
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction).disabled(working)
            }
            if current == .sharedApp {
                Button(SharedAppConsent.confirmLabel) { applySharedApp() }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
            }
            if current != .defaultSignIn, method != nil {
                Button("Sign in") { submit() }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
                    .disabled(!canSubmit)
            }
        }
    }

    /// Moves to `next`; drafts stay as typed. Going back puts focus on the row that was left.
    private func go(_ next: AddAccountScreen, restoring previous: AddAccountScreen? = nil) {
        error = nil
        consentNeeded = nil
        showSetup = false
        screen = next
        focus = previous ?? next
    }

    /// Through the ordinary client-id change, then on to its sign-in page; no browser opens yet.
    /// Cancelling the sign-in afterwards keeps the registration that was explicitly chosen.
    private func applySharedApp() {
        do {
            try model.applyClientId(AppSettings.sharedClientId)
            go(.defaultSignIn)
        } catch {
            self.error = (error as? PIMError)?.userMessage ?? error.localizedDescription
        }
    }

    private func submit() {
        // One sign-in at a time: a repeated Return while the browser is open does nothing.
        guard canSubmit, let chosen = method else { return }
        working = true
        Task {
            defer { working = false }
            error = nil
            consentNeeded = nil
            let previousNotice = model.notice
            // The model rechecks policy and availability itself and never substitutes a method.
            if await model.addAccount(method: chosen) {
                dismiss()
            } else {
                // Consent is told apart from other failures: a sign-in nobody approved is not "no roles".
                if model.notice == PIMError.consentRequired.userMessage { consentNeeded = chosen } else { error = model.notice }
                model.notice = previousNotice
            }
        }
    }
}

/// A supported-feature line: the check is decoration, the text carries the meaning.
private struct SupportedFeature: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 8) {
            configuration.icon.font(.callout.weight(.semibold)).foregroundStyle(PanelTheme.accent).accessibilityHidden(true)
            configuration.title
        }
    }
}

/// Microsoft's four-square mark, as its sign-in branding guidance draws it.
private struct MicrosoftMark: View {
    var body: some View {
        Grid(horizontalSpacing: 1, verticalSpacing: 1) {
            GridRow { square(0xF25022); square(0x7FBA00) }
            GridRow { square(0x00A4EF); square(0xFFB900) }
        }
        .accessibilityHidden(true)
    }
    private func square(_ rgb: UInt32) -> some View {
        Color(red: Double(rgb >> 16 & 0xFF) / 255, green: Double(rgb >> 8 & 0xFF) / 255, blue: Double(rgb & 0xFF) / 255)
            .frame(width: 7, height: 7)
    }
}

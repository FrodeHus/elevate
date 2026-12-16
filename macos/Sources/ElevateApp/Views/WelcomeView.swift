import SwiftUI
import ElevateCore

/// The panel before there is an account: one action, Add account, into the same dialog the
/// sidebar opens. What it offers is `EmptyPanel`, read live from the model, so a policy or
/// registration change shows here at once. No tutorial and no first-run preference.
struct WelcomeView: View {
    @Environment(AppModel.self) private var model
    let state: EmptyPanel

    var body: some View {
        VStack(spacing: 12) {
            Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 48, height: 48)
                .accessibilityHidden(true)
            Text(state == .unavailable ? "Sign-in is unavailable" : "Welcome to Elevate")
                .font(.title2.weight(.semibold)).accessibilityAddTraits(.isHeader)
            // First run is where a user forms their idea of whose software this is, so the
            // organization's attribution sits directly under the title.
            if let branding = model.branding {
                Text(branding.firstRunLine).font(.subheadline).foregroundStyle(.secondary)
            }
            Text(message).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            if state == .welcome, model.addAccountRoutes.defaultUsable {
                Text(model.settings.isClientIdManaged ? "Managed by your organization" : registrationTag)
                    .font(.caption.weight(.medium)).foregroundStyle(PanelTheme.accent)
                    .padding(.horizontal, 8).padding(.vertical, 2)
                    .background(PanelTheme.selected, in: RoundedRectangle(cornerRadius: 6))
            }
            primary.frame(width: 260).padding(.top, 4)
            if state == .welcome {
                Button("Import configuration") { TransferPanels.startImport(model, fromWelcome: true) }
                    .buttonStyle(.link)
            }
            // Opening the consent page proves nothing, so it never stands in for Add account.
            if state == .welcome, let consent = model.sharedAppAdminConsentURL() {
                Button("Grant admin consent…") { NSWorkspace.shared.open(consent) }.buttonStyle(.link).font(.callout)
            }
            if let branding = model.branding, let url = branding.supportDestination, state != .unavailable {
                Link("Get help from \(branding.supportLabel)", destination: url).font(.caption)
            } else if model.branding == nil {
                DocsLinksRow()
            }
        }
        .padding(24)
        .frame(maxWidth: .infinity)
    }

    private var message: String {
        switch state {
        case .needsSettings: "Set the application (client) ID your IT team supplied in Settings to sign in."
        case .unavailable: "Your organization hasn't enabled a sign-in method for this device."
        default: "See your eligible roles across tenants and request access when you need it."
        }
    }

    private var registrationTag: String {
        model.usesSharedApp ? "Shared Elevate app" : "Elevate app registration"
    }

    @ViewBuilder private var primary: some View {
        switch state {
        case .welcome:
            Button {
                model.openAddAccount()
            } label: { Text("Add account…").frame(maxWidth: .infinity) }
                .buttonStyle(.borderedProminent).controlSize(.large)
        case .needsSettings:
            Button { model.openSettings(.registration) } label: { Text("Open Settings").frame(maxWidth: .infinity) }
                .buttonStyle(.borderedProminent).controlSize(.large)
        default:
            // Only the organization's own help; never a way around its policy.
            if let branding = model.branding, let url = branding.supportDestination {
                Link(destination: url) { Text("Contact \(branding.supportLabel)").frame(maxWidth: .infinity) }
                    .buttonStyle(.borderedProminent).controlSize(.large)
            }
        }
    }
}

import SwiftUI

/// The one place the shared-app confirmation text lives, so Add account and Settings offer
/// the project-provided registration on identical terms.
enum SharedAppConsent {
    static let title = "Use the shared Elevate app?"
    static let confirmLabel = "Use shared app"
    static let quickStartLabel = "Quick start with the shared Elevate app…"
    static let message = """
        The Elevate project provides an optional multi-tenant app registration for quick starts \
        and testing, so you do not have to create your own. It has no client secret and only the \
        delegated permissions listed in the app registration guide. It is offered as a convenience \
        with no SLA: it may change or be withdrawn at any time. Organizations that need full \
        control should register their own app. An administrator must grant consent once per tenant \
        before sign-in works.
        """
}

/// The shared app's full disclosure, as a page of Add account and of Settings → App registration.
struct SharedAppDisclosure: View {
    var body: some View {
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
    }
}

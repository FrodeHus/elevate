import SwiftUI
import ElevateCore

/// Full account row shown between accounts. With `soleTenant` set the account has exactly one
/// tenant, so this row also carries that tenant's name, pills, active count and menu items, and
/// the tenant header is not shown at all.
struct IdentityHeader: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let identity: Identity
    var soleTenant: TenantContext? = nil

    private var activeCount: Int {
        guard let t = soleTenant else { return 0 }
        return model.roles(for: t.id, tab: model.panelTab).filter { model.assignment(for: $0.key)?.status == .active }.count
    }

    @State private var signingIn = false
    @State private var confirmRemoveTenant = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    /// The person's name leads; the UPN is the caption. A name survives the row's width where a
    /// UPN middle-truncates to "ops.....com" as soon as a pill or button joins the line.
    private var primaryName: String {
        let name = identity.displayName.trimmingCharacters(in: .whitespaces)
        return name.isEmpty ? identity.upn : name
    }

    private var caption: String {
        // An account signed in with a method the organization has since withheld keeps its roles
        // but can never sign in again; the row says so where the tenant line would be.
        if !model.isMethodAllowed(identity.signInMethod) { return AppModel.disallowedMethodCaption }
        guard let t = soleTenant else { return identity.upn }
        return t.source == .home ? "\(identity.upn) · \(t.displayName) · home" : "\(identity.upn) · \(t.displayName)"
    }

    private var signInHelp: String { identity.signInSummary }

    private static let signInNeededHelp =
        "The saved sign-in for this account is gone. Sign in again to keep its tenants and roles, or sign out to remove it."

    var body: some View {
        let expanded = !model.collapsedIdentities.contains(identity.id)
        let needsSignIn = model.needsSignIn(identity.id)
        HStack(spacing: 8) {
            Button { withAnimation(reduceMotion ? nil : .snappy) { model.toggleIdentity(identity.id) } } label: {
                HStack(spacing: 8) {
                    Image(systemName: "chevron.right").rotationEffect(.degrees(expanded ? 90 : 0))
                        .font(.caption.weight(.semibold)).foregroundStyle(.secondary).frame(width: 12)
                    Image(systemName: "person.crop.circle.fill").foregroundStyle(Color.accentColor)
                        .help(signInHelp)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(primaryName).font(.subheadline.weight(.semibold)).lineLimit(1)
                        Text(caption).font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(expanded ? "Collapse account \(primaryName)" : "Expand account \(primaryName)")
            .accessibilityHint(signInHelp)
            HStack(spacing: 6) {
                // Each tenant header carries its own status glyph; the account-level badge only covers the
                // moment before any tenant is known.
                if model.tenants(for: identity.id).isEmpty, let reason = identity.signInMethod.entraViewOnlyReason {
                    ViewOnlyBadge(reason: reason)
                }
                if needsSignIn {
                    // A glyph, not a pill: the Sign in button beside it already says what to do, and
                    // a pill here squeezed the name out of the row.
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.caption).foregroundStyle(PanelTheme.danger)
                        .help(Self.signInNeededHelp)
                        .accessibilityLabel("Sign-in needed: \(Self.signInNeededHelp)")
                } else if let t = soleTenant {
                    TenantPills(tenant: t)
                }
            }
            Spacer(minLength: 8)
            if needsSignIn {
                // The retry lives on the row itself: the flagged account is exactly the one the
                // user must act on, and a menu item alone is easy to miss.
                if signingIn {
                    ProgressView().controlSize(.mini)
                } else {
                    let allowed = model.isMethodAllowed(identity.signInMethod)
                    Button("Sign in") { retry() }
                        .controlSize(.small)
                        .disabled(!allowed)
                        .help(allowed ? "Sign in again as \(identity.upn)" : AppModel.disallowedMethodCaption)
                }
            } else if activeCount > 0 {
                Text("\(activeCount) active").font(.caption).foregroundStyle(.secondary)
            }
            HeaderMenu(label: "Account actions") {
                IdentityMenuItems(identity: identity) {
                    if let t = soleTenant {
                        Divider()
                        TenantMenuItems(tenant: t, confirmRemove: $confirmRemoveTenant)
                    }
                }
            }
        }
        .padding(.horizontal, PanelMetrics.headerInset)
        .padding(.vertical, 7)
        .frame(maxWidth: .infinity, alignment: .leading)
        // A neutral fill keeps the primary text at full contrast in both appearances; the accent
        // survives as the glyph and a left edge, which is enough to tell accounts from tenants.
        // Opaque under the tint: this row pins while the list scrolls, and a translucent fill let
        // the rows beneath show through it in a Liquid Glass window.
        .background {
            ZStack {
                Color(nsColor: .windowBackgroundColor)
                Rectangle().fill(.quaternary.opacity(0.5))
            }
        }
        .overlay(alignment: .leading) { Rectangle().fill(Color.accentColor).frame(width: 3) }
        .overlay(alignment: .bottom) { Divider() }
        // Row chrome (padding, background, accent bar) applies above so it stays confined to the
        // row itself; the confirmation card below sits outside it, inset to match by its own
        // `PanelMetrics.headerInset` padding. See InlineConfirm.swift for why these are inline
        // rather than `confirmationDialog`.
        .modifier(SoleTenantRemoval(tenant: soleTenant, isPresented: $confirmRemoveTenant))
    }

    private func open(_ route: PanelRoute) {
        openWindow(value: route)
        NSApp.activate(ignoringOtherApps: true)
    }

    private func retry() {
        guard !signingIn else { return }
        signingIn = true
        Task {
            await model.retrySignIn(identity)
            signingIn = false
        }
    }
}

extension Identity {
    var signInSummary: String { "\(upn), signed in with \(signInMethod.detailedName)" }
}

/// The account menu, shared by the list's account row and the sidebar. `beforeSignOut` lets a row
/// add its own items above Sign out. Sign out only raises `model.signOutRequest`; the main column
/// renders the card (`signOutConfirmation()`), since the sidebar is too narrow for it.
struct IdentityMenuItems<Extra: View>: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let identity: Identity
    @ViewBuilder var beforeSignOut: () -> Extra

    var body: some View {
        let needsSignIn = model.needsSignIn(identity.id)
        Text(identity.signInSummary)
        Divider()
        if needsSignIn {
            Button("Sign in again") { Task { await model.retrySignIn(identity) } }
                .disabled(model.isAccountBusy(identity.id) || !model.isMethodAllowed(identity.signInMethod))
            Divider()
        }
        Button("Discover tenants…") { model.openAccountPage(.discover(identity.id)) }
        Button("Add tenant…") { model.openAccountPage(.addTenant(identity.id)) }
        Button(identity.signInMethod.isOwnApp ? "Change app registration…" : "Upgrade to Entra app registration…") {
            open(.changeRegistration(identity.id))
        }
        .disabled(!model.canChangeRegistration(for: identity) || model.isAccountBusy(identity.id))
        beforeSignOut()
        Divider()
        Button("Sign out…", role: .destructive) { model.signOutRequest = identity.id }
    }

    private func open(_ route: PanelRoute) {
        openWindow(value: route)
        NSApp.activate(ignoringOtherApps: true)
    }
}

extension IdentityMenuItems where Extra == EmptyView {
    init(identity: Identity) { self.init(identity: identity) { EmptyView() } }
}

extension View {
    /// The "Sign out?" card for `model.signOutRequest`, rendered below this view.
    func signOutConfirmation() -> some View { modifier(SignOutConfirmation()) }
}

private struct SignOutConfirmation: ViewModifier {
    @Environment(AppModel.self) private var model

    func body(content: Content) -> some View {
        if let identity = model.signOutRequest.flatMap({ model.identity($0) }) {
            let n = model.tenants(for: identity.id).count
            let entries = model.localEntries { $0.identityId == identity.id }.map { ", \($0)" } ?? ""
            content.inlineConfirmation(
                "Sign out \(identity.upn)?",
                message: "Elevate removes this account's saved sign-in and forgets \(n == 1 ? "its tenant" : "its \(n) tenants")\(entries). This does not end active access: deactivate it under Active access first. You can add the account again later.",
                confirmTitle: "Sign out",
                isPresented: Binding(get: { true }, set: { if !$0 { model.signOutRequest = nil } }),
                linksActiveAccess: true
            ) { model.signOut(identity) }
        } else {
            content
        }
    }
}

/// Attaches the remove-tenant confirmation only when the account row stands in for its sole tenant.
private struct SoleTenantRemoval: ViewModifier {
    let tenant: TenantContext?
    @Binding var isPresented: Bool
    func body(content: Content) -> some View {
        if let tenant {
            content.removeTenantConfirmation(tenant, isPresented: $isPresented)
        } else {
            content
        }
    }
}

/// Small tinted capsule for a status the user should notice but not read at length; the full
/// text is the tooltip. Used for "Azure roles only" and for a failed discovery.
struct StatusPill: View {
    let text: String
    var tint: Color = PanelTheme.attention
    let help: String
    var body: some View {
        Text(text).font(.caption2.weight(.medium))
            .padding(.horizontal, 5).padding(.vertical, 1)
            .background(tint.opacity(0.2), in: Capsule())
            .foregroundStyle(.primary)
            .help(help)
            .accessibilityLabel("\(text): \(help)")
    }
}

/// "Azure roles only" pill, same on account headers and tenant headers.
struct ViewOnlyBadge: View {
    let reason: String
    var body: some View { StatusPill(text: "Azure roles only", help: reason) }
}

/// The "…" menu at the trailing edge of a header. Pinned to a fixed width with its indicator
/// hidden so its click target is the glyph alone and never the rest of the row.
struct HeaderMenu<Content: View>: View {
    let label: String
    @ViewBuilder let content: () -> Content
    var body: some View {
        Menu(content: content) { Image(systemName: "ellipsis.circle") }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .frame(width: 22, height: 20)
            .fixedSize()
            .help(label)
            .accessibilityLabel(label)
    }
}

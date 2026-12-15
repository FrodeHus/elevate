import SwiftUI
import AppKit
import ElevateCore

/// Keep navigation in a single scroll area so long account lists cannot push out Settings.
struct PanelSidebar: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            SidebarBrand()
            if model.emptyPanel == nil {
                ScrollView {
                    VStack(alignment: .leading, spacing: 21) {
                        overview
                        if !model.sidebarFavorites.isEmpty || !model.suggestedFavorites.isEmpty || !model.sidebarProfiles.isEmpty { quickAccess }
                        TenantsSection()
                    }
                }
                .frame(maxHeight: .infinity)
            } else {
                Spacer(minLength: 0)
            }
            Divider()
            // Omitted when policy permits no route at all; Settings stays reachable regardless.
            if model.emptyPanel != .unavailable {
                SidebarRowButton(accessibilityLabel: "Add account", action: {
                    openWindow(value: PanelRoute.addAccount)
                    NSApp.activate(ignoringOtherApps: true)
                }) {
                    Image(systemName: "plus").frame(width: 14)
                    Text("Add account…").lineLimit(1)
                }
                .padding(.top, 4)
            }
            SidebarRowButton(selected: model.panelSelection == .settings, accessibilityLabel: "Settings", action: {
                model.select(.settings)
            }) {
                Image(systemName: "gearshape").frame(width: 14)
                Text("Settings")
            }
            .keyboardShortcut(",")
            .padding(.bottom, 4)
        }
        .padding(.horizontal, 8)
        .frame(maxHeight: .infinity)
        .background(PanelTheme.sidebar)
    }

    private var overview: some View {
        VStack(alignment: .leading, spacing: 2) {
            SidebarRowButton(selected: model.panelContent == .home && model.accessView != .review,
                             accessibilityLabel: "Active access, \(model.totalActiveCount)", action: {
                model.openActiveOverview()
            }) {
                Image(systemName: "clock").frame(width: 14)
                Text("Active access").lineLimit(1).minimumScaleFactor(0.85)
                Spacer(minLength: 0)
                Text("\(model.totalActiveCount)").fontWeight(.semibold).monospacedDigit()
                    .foregroundStyle(model.totalActiveCount > 0 ? AnyShapeStyle(PanelTheme.active) : AnyShapeStyle(.secondary))
            }
            // Its own line: what waits on this user is not access they hold.
            if model.pendingApprovalCount > 0 {
                SidebarRowButton(selected: (model.panelContent == .home && model.accessView == .review)
                                    || model.reviewingRequest.map { model.panelContent == .reviewRequest($0) } == true,
                                 accessibilityLabel: "To review, \(model.pendingApprovalCount)", action: {
                    model.openReview()
                }) {
                    Image(systemName: "person.badge.clock").frame(width: 14)
                    Text("To review").lineLimit(1)
                    Spacer(minLength: 0)
                    Text("\(model.pendingApprovalCount)").fontWeight(.semibold).monospacedDigit().foregroundStyle(PanelTheme.attention)
                }
            }
            SidebarRowButton(selected: model.panelContent == .roleList, accessibilityLabel: "All tenants", action: {
                model.select(.allTenants)
                model.browsing = true
            }) {
                Image(systemName: "building.2").frame(width: 14)
                Text("All tenants")
            }
        }
    }

    /// Starred roles and pinned profiles in one place. A favourite is a profile underneath, and is
    /// listed once: as the star.
    private var quickAccess: some View {
        @Bindable var model = model
        let favorites = model.sidebarFavorites
        let pinned = model.pinnedProfiles.filter { !$0.isSidebarFavorite }
        let profiles = model.sidebarProfiles
        let unpinnedSelected = profiles.contains { !$0.pinned && model.panelSelection == .profile($0.id) }
        let collapsed = Binding(get: { model.settings.sidebarProfilesCollapsed }, set: { model.settings.sidebarProfilesCollapsed = $0 })
        return VStack(alignment: .leading, spacing: 3) {
            HStack {
                SectionHeader(title: "Quick access", accessibilityName: "quick access",
                              collapsedSummary: "\(favorites.count + pinned.count)", collapsed: collapsed) {
                    Text("\(favorites.count + pinned.count)").font(.caption).monospacedDigit()
                }
                if !collapsed.wrappedValue && !profiles.isEmpty {
                    Button { model.allProfilesOpen.toggle() } label: {
                        Text("All \(profiles.count)").font(.caption)
                            .padding(.horizontal, 6).padding(.vertical, 2)
                            .foregroundStyle(Color.secondary)
                            .background(unpinnedSelected ? PanelTheme.selected : .clear, in: Capsule())
                            .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                    .help("All profiles: search, run, pin and manage")
                    .accessibilityLabel("All profiles, \(profiles.count)")
                    .accessibilityAddTraits(unpinnedSelected ? .isSelected : [])
                    .popover(isPresented: $model.allProfilesOpen, arrowEdge: .trailing) {
                        AllProfilesPopover(dismiss: { model.allProfilesOpen = false })
                    }
                }
            }
            .padding(.horizontal, 8)
            if !collapsed.wrappedValue {
                ForEach(favorites) { profile in
                    if let key = profile.entries.first?.roleKey {
                        let tenant = model.tenant(key.tenantKey)?.displayName ?? key.tenantId
                        let account = model.identity(key.identityId)?.upn ?? key.identityId
                        SidebarRowButton(selected: model.panelSelection == .profile(profile.id), height: 40,
                                         accessibilityLabel: "Favorite: \(profile.name), \(tenant), \(account)", action: {
                            model.showProfile(profile.id)
                        }) {
                            Image(systemName: "star.fill").font(.caption).frame(width: 16).foregroundStyle(PanelTheme.favorite)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(profile.name).lineLimit(1).truncationMode(.middle)
                                Text(tenant).font(.caption).lineLimit(1).truncationMode(.middle).foregroundStyle(Color.secondary)
                            }
                        }
                        .contextMenu { ProfileMenuItems(profile: profile) }
                    }
                }
                ForEach(pinned) { ProfileButton(profile: $0) }
                ForEach(model.suggestedFavorites) { suggestionRow($0) }
            }
        }
    }

    /// A role used often enough to suggest starring: the row shows it without starring, the buttons add or dismiss.
    private func suggestionRow(_ role: EligibleRole) -> some View {
        let key = role.key
        let name = role.displayName
        let tenant = model.tenant(key.tenantKey)?.displayName ?? key.tenantId
        return SidebarRowButton(height: 40, grows: true, accessibilityLabel: "Suggested favorite: \(name), \(tenant)", action: {
            model.showSuggestion(key)
        }) {
            Image(systemName: "star").font(.caption2).frame(width: 12).foregroundStyle(PanelTheme.favorite)
            VStack(alignment: .leading, spacing: 2) {
                // A role name is too long for the space beside the buttons: wrap it once before cutting.
                Text(name).lineLimit(2).truncationMode(.tail).fixedSize(horizontal: false, vertical: true)
                    // The buttons sit beside the name only, so the tenant caption keeps the full width.
                    .padding(.trailing, 44)
                Text("Suggested · \(tenant)").font(.caption).lineLimit(1).truncationMode(.tail)
                    .foregroundStyle(Color.secondary)
            }
            .padding(.vertical, 4)
        }
        .overlay(alignment: .topTrailing) {
            HStack(spacing: 6) {
                Button { _ = model.setFavorite(key, name: name, true) } label: { Image(systemName: "plus") }
                    .help("Add to favorites")
                    .accessibilityLabel("Add \(name), \(tenant) to favorites")
                Button { model.dismissSuggestion(key) } label: { Image(systemName: "xmark") }
                    .help("Dismiss suggestion")
                    .accessibilityLabel("Dismiss suggestion for \(name), \(tenant)")
            }
            .buttonStyle(.borderless).font(.caption).padding(.trailing, 8).padding(.top, 7)
        }
        .help("\(name)\nSuggested · \(tenant)")
        .contextMenu {
            Button("Add to favorites") { _ = model.setFavorite(key, name: name, true) }
            Button("Dismiss suggestion") { model.dismissSuggestion(key) }
        }
    }
}

/// The app's mark and name over a sidebar.
struct SidebarBrand: View {
    var body: some View {
        HStack(spacing: 7) {
            // The app's own mark (the menu bar icon's template), not a look-alike symbol.
            Image("MenuBarIcon").renderingMode(.template).resizable().scaledToFit().frame(width: 18, height: 18)
                .foregroundStyle(Color.accentColor)
                .accessibilityHidden(true)
            Text("Elevate").font(.title2.bold())
        }
        .padding(.horizontal, 9).frame(height: 52)
    }
}

/// A full-width sidebar row: a plain button with a fixed height, an optional selected fill and the
/// state in its accessibility label.
struct SidebarRowButton<Label: View>: View {
    var selected = false
    var height: CGFloat = 28
    /// The row may grow past `height` when its label wraps.
    var grows = false
    var tint: Color? = nil
    let accessibilityLabel: String
    let action: () -> Void
    @ViewBuilder let label: () -> Label
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) { label() }
                .font(.callout)
                .padding(.horizontal, 8)
                .frame(maxWidth: .infinity, minHeight: height, maxHeight: grows ? nil : height, alignment: .leading)
                .foregroundStyle(tint ?? Color.primary)
                .background(selected ? PanelTheme.selected : (hovering ? PanelTheme.hover : .clear),
                            in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                .onHover { hovering = $0 }
                .contentShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(accessibilityLabel)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

}

/// A clickable section title with a disclosure chevron; `badge` is shown while the section is collapsed.
private struct SectionHeader<Badge: View>: View {
    let title: LocalizedStringKey
    let accessibilityName: String
    /// What the badge says, for VoiceOver while collapsed (the button's label hides its children).
    var collapsedSummary = ""
    @Binding var collapsed: Bool
    @ViewBuilder let badge: () -> Badge
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        Button { withAnimation(reduceMotion ? nil : .snappy) { collapsed.toggle() } } label: {
            HStack(spacing: 4) {
                Image(systemName: "chevron.right").rotationEffect(.degrees(collapsed ? 0 : 90))
                    .font(.system(size: 8, weight: .semibold)).frame(width: 8)
                Text(title).font(.caption.weight(.semibold)).textCase(.uppercase)
                Spacer(minLength: 4)
                if collapsed { badge() }
            }
            .foregroundStyle(.secondary)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(collapsed ? "Expand \(accessibilityName)" : "Collapse \(accessibilityName)")
        .accessibilityValue(collapsed ? "collapsed" + (collapsedSummary.isEmpty ? "" : ", \(collapsedSummary)") : "expanded")
    }
}

// MARK: Profiles

private struct ProfileButton: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let profile: ActivationProfile

    private var help: String {
        var text = "\(profile.name) (\(ProfileSummary.caption(entries: profile.entries)))"
        if model.settings.hotKeyProfileId == profile.id, let hotKey = model.settings.hotKey { text += " · \(hotKey.display)" }
        return text + "\nClick to open. Option-click to run with the last reason and durations"
    }

    var body: some View {
        SidebarRowButton(selected: model.panelSelection == .profile(profile.id), height: 40,
                         accessibilityLabel: "\(profile.name), \(ProfileSummary.caption(entries: profile.entries))",
                         action: {
            ProfileActions.run(profile.id, model: model, openWindow: openWindow,
                               silentlyIfPossible: NSEvent.modifierFlags.contains(.option), inPanel: true)
        }) {
            Image(systemName: profile.source == .managed ? "building.2" : "bolt").font(.caption)
                .foregroundStyle(PanelTheme.profile).frame(width: 16)
            VStack(alignment: .leading, spacing: 2) {
                Text(profile.name).lineLimit(1).truncationMode(.tail)
                Text("Profile · \(ProfileSummary.caption(entries: profile.entries))").font(.caption).lineLimit(1).foregroundStyle(Color.secondary)
            }
        }
        .help(help)
        .contextMenu { ProfileMenuItems(profile: profile) }
    }
}

// MARK: Tenants

private struct TenantsSection: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        let total = model.totalActiveCount
        VStack(alignment: .leading, spacing: 2) {
            SectionHeader(title: "Tenants", accessibilityName: "tenants",
                          collapsedSummary: ([total > 0 ? "\(total) active" : nil, model.sidebarNeedsAttention ? "needs attention" : nil].compactMap { $0 }).joined(separator: ", "),
                          collapsed: Binding(get: { model.settings.sidebarTenantsCollapsed }, set: { model.settings.sidebarTenantsCollapsed = $0 })) {
                HStack(spacing: 4) {
                    if model.sidebarNeedsAttention {
                        Image(systemName: "exclamationmark.triangle.fill").font(.caption2).foregroundStyle(PanelTheme.attention)
                            .accessibilityLabel("needs attention")
                    }
                    if total > 0 { Text("\(total)").font(.caption).foregroundStyle(PanelTheme.active).monospacedDigit() }
                }
            }
            .padding(.horizontal, 8).padding(.bottom, 2)
            if !model.settings.sidebarTenantsCollapsed { ForEach(model.identities) { IdentityBlock(identity: $0) } }
        }
        .padding(.bottom, 8)
    }
}

private struct IdentityBlock: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let identity: Identity
    @State private var signingIn = false

    var body: some View {
        let collapsed = model.collapsedIdentities.contains(identity.id)
        let needsSignIn = model.needsSignIn(identity.id)
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 4) {
                Button { withAnimation(reduceMotion ? nil : .snappy) { model.toggleIdentity(identity.id) } } label: {
                    HStack(spacing: 3) {
                        Image(systemName: "chevron.right").rotationEffect(.degrees(collapsed ? 0 : 90))
                            .font(.system(size: 8, weight: .semibold)).frame(width: 8)
                        Text(identity.upn).font(.caption.weight(.medium)).lineLimit(2)
                            .fixedSize(horizontal: false, vertical: true).truncationMode(.middle)
                        Spacer(minLength: 0)
                    }
                    .foregroundStyle(.secondary)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help(identity.upn + "\n" + identity.signInSummary)
                .accessibilityLabel(collapsed ? "Expand account \(identity.upn)" : "Collapse account \(identity.upn)")
                Menu { IdentityMenuItems(identity: identity) } label: { Image(systemName: "ellipsis") }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                    .accessibilityLabel("Account menu for \(identity.upn)")
            }
            .padding(.leading, 8).padding(.trailing, 4).padding(.top, 12)
            if needsSignIn {
                let allowed = model.isMethodAllowed(identity.signInMethod)
                SidebarRowButton(tint: PanelTheme.attention, accessibilityLabel: "Sign in, \(identity.upn)", action: retry) {
                    if signingIn {
                        ProgressView().controlSize(.mini)
                    } else {
                        Image(systemName: "exclamationmark.triangle").font(.caption).frame(width: 12)
                    }
                    Text("Sign in").fontWeight(.semibold).lineLimit(1)
                }
                .background(PanelTheme.attention.opacity(0.16), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                .disabled(signingIn || !allowed)
                .onScrollVisibilityChange(threshold: 0.9) { visible in
                    if visible && allowed { model.visibleSignInActions.insert(identity.id) }
                    else { model.visibleSignInActions.remove(identity.id) }
                }
                .onDisappear { model.visibleSignInActions.remove(identity.id) }
                .help(allowed ? "Sign in again as \(identity.upn)" : AppModel.disallowedMethodCaption)
            }
            if !collapsed {
                ForEach(model.tenants(for: identity.id)) { tenant in
                    TenantButton(tenant: tenant).disabled(needsSignIn).opacity(needsSignIn ? 0.5 : 1)
                }
            }
        }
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

private struct TenantButton: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext

    private var error: String? { model.tenantErrors[tenant.id] ?? tenant.lastDiscoveryError }

    private var help: String {
        var lines = [tenant.displayName]
        if tenant.discoveryMode == .manualRoles { lines.append("Roles listed by hand") }
        if let r = model.entraViewOnlyReason(for: tenant.id) { lines.append(r) }
        if let r = tenant.azureUnavailableReason { lines.append(r) }
        if let r = tenant.groupsUnavailableReason { lines.append(r) }
        if let error { lines.append("Failed: \(error)") }
        return lines.joined(separator: "\n")
    }

    var body: some View {
        let mark = model.sidebarMark(for: tenant.id)
        let selected = model.panelSelection == .tenant(tenant.id)
        SidebarRowButton(selected: selected, height: 28,
                         accessibilityLabel: "\(tenant.displayName)\(markDescription(mark))",
                         action: { model.select(.tenant(tenant.id)) }) {
            TenantMonogram(name: tenant.displayName, tenantId: tenant.id.tenantId, size: 18)
            Text(tenant.displayName).lineLimit(1).truncationMode(.tail)
            Spacer(minLength: 0)
            switch mark {
            case .active(let n): Text("\(n)").foregroundStyle(PanelTheme.active).monospacedDigit()
            case .error: Image(systemName: "exclamationmark.triangle").font(.caption).foregroundStyle(PanelTheme.danger)
            case .none: EmptyView()
            }
        }
        .help(help)
    }

    private func markDescription(_ mark: TenantMark) -> String {
        switch mark {
        case .active(let n): ", \(n) active"
        case .error: ", needs attention"
        case .none: ""
        }
    }
}

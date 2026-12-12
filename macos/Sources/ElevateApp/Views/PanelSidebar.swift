import SwiftUI
import AppKit
import ElevateCore

/// Keep navigation in a single scroll area so long account lists cannot push out Settings.
struct PanelSidebar: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @State private var favoritesCollapsed = false

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Label("Elevate", systemImage: "sidebar.left")
                .font(.title3.bold()).padding(.horizontal, 9).frame(height: 52)
            if model.isConfigured && !model.identities.isEmpty {
                ScrollView {
                    VStack(alignment: .leading, spacing: 21) {
                        overview
                        if !model.sidebarFavorites.isEmpty || !model.suggestedFavorites.isEmpty { favoritesSection }
                        if !model.sidebarProfiles.isEmpty { ProfilesSection() }
                        TenantsSection()
                    }
                }
                .frame(maxHeight: .infinity)
            } else {
                Spacer(minLength: 0)
            }
            Divider()
            SidebarRowButton(accessibilityLabel: "Add account", action: {
                openWindow(value: PanelRoute.addAccount)
                NSApp.activate(ignoringOtherApps: true)
            }) {
                Image(systemName: "plus").frame(width: 14)
                Text("Add account…").lineLimit(1)
            }
            .padding(.top, 4)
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
        .background(Color.accentColor.opacity(0.055))
        .overlay(alignment: .trailing) { Divider() }
    }

    private var overview: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Overview").font(.caption.weight(.semibold)).foregroundStyle(.secondary).padding(.leading, 8)
            SidebarRowButton(selected: model.panelContent == .home,
                             accessibilityLabel: "Active access, \(model.totalActiveCount)", action: {
                model.openActiveOverview()
            }) {
                Image(systemName: "clock").frame(width: 14)
                Text("Active access").lineLimit(1).minimumScaleFactor(0.85)
                Spacer(minLength: 0)
                Text("\(model.totalActiveCount)").monospacedDigit()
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

    private var favoritesSection: some View {
        let favorites = model.sidebarFavorites
        let suggestions = model.suggestedFavorites
        return VStack(alignment: .leading, spacing: 3) {
            SectionHeader(title: "Favorites", accessibilityName: "favorites",
                          collapsedSummary: "\(favorites.count)", collapsed: $favoritesCollapsed) {
                Text("\(favorites.count)").monospacedDigit()
            }
            .padding(.horizontal, 8)
            if !favoritesCollapsed {
                ForEach(favorites) { profile in
                    if let key = profile.entries.first?.roleKey {
                        let tenant = model.tenant(key.tenantKey)?.displayName ?? key.tenantId
                        let account = model.identity(key.identityId)?.upn ?? key.identityId
                        let selected = model.panelSelection == .profile(profile.id)
                        SidebarRowButton(selected: selected, height: 40,
                                         accessibilityLabel: "\(profile.name), \(tenant), \(account)", action: {
                            model.showProfile(profile.id)
                        }) {
                            Image(systemName: "star.fill").font(.caption2).frame(width: 12)
                                .foregroundStyle(selected ? Color.white : Color.orange)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(profile.name).lineLimit(1).truncationMode(.middle)
                                Text(tenant).font(.caption).lineLimit(1).truncationMode(.middle)
                                    .foregroundStyle(selected ? Color.white.opacity(0.85) : Color.secondary)
                            }
                        }
                        .help("\(profile.name)\n\(tenant) · \(account)")
                        .contextMenu { ProfileMenuItems(profile: profile) }
                    }
                }
                ForEach(suggestions) { suggestionRow($0) }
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
            Image(systemName: "star").font(.caption2).frame(width: 12).foregroundStyle(Color.orange)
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

/// A full-width sidebar row: a plain button with a fixed height, an optional selected fill and the
/// state in its accessibility label.
private struct SidebarRowButton<Label: View>: View {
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
                .foregroundStyle(selected ? Color.white : (tint ?? Color.primary))
                .background(selected ? Color.accentColor : (hovering ? Color.primary.opacity(0.07) : .clear),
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
                Text(title).font(.caption.weight(.semibold))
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

private struct ProfilesSection: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        let selection = model.panelSelection
        let profiles = model.sidebarProfiles
        let pinned = model.pinnedProfiles.filter { !$0.isSidebarFavorite }
        let unpinnedSelected = profiles.contains { !$0.pinned && selection == .profile($0.id) }
        VStack(alignment: .leading, spacing: 2) {
            HStack {
                SectionHeader(title: "Profiles", accessibilityName: "profiles", collapsedSummary: "\(profiles.count)",
                              collapsed: Binding(get: { model.settings.sidebarProfilesCollapsed }, set: { model.settings.sidebarProfilesCollapsed = $0 })) {
                    Text("\(profiles.count)").font(.caption).monospacedDigit()
                }
                if !model.settings.sidebarProfilesCollapsed {
                    Button { model.allProfilesOpen.toggle() } label: {
                        Text("All \(profiles.count)").font(.caption)
                            .padding(.horizontal, 6).padding(.vertical, 2)
                            .foregroundStyle(unpinnedSelected ? Color.white : Color.secondary)
                            .background(unpinnedSelected ? Color.accentColor : .clear, in: Capsule())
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
            if !model.settings.sidebarProfilesCollapsed {
                ForEach(pinned) { ProfileButton(profile: $0) }
            }
        }
        .padding(.bottom, 8)
    }
}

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
        SidebarRowButton(selected: model.panelSelection == .profile(profile.id), height: 28,
                         accessibilityLabel: "\(profile.name), \(ProfileSummary.caption(entries: profile.entries))",
                         action: {
            ProfileActions.run(profile.id, model: model, openWindow: openWindow,
                               silentlyIfPossible: NSEvent.modifierFlags.contains(.option), inPanel: true)
        }) {
            Image(systemName: profile.source == .managed ? "building.2" : "bolt.fill").font(.caption2)
                .foregroundStyle(model.panelSelection == .profile(profile.id) ? Color.white : Color.secondary).frame(width: 12)
            Text(profile.name).lineLimit(1).truncationMode(.tail)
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
            SectionHeader(title: "Accounts", accessibilityName: "accounts",
                          collapsedSummary: ([total > 0 ? "\(total) active" : nil, model.sidebarNeedsAttention ? "needs attention" : nil].compactMap { $0 }).joined(separator: ", "),
                          collapsed: Binding(get: { model.settings.sidebarTenantsCollapsed }, set: { model.settings.sidebarTenantsCollapsed = $0 })) {
                HStack(spacing: 4) {
                    if model.sidebarNeedsAttention {
                        Image(systemName: "exclamationmark.triangle.fill").font(.caption2).foregroundStyle(.orange)
                            .accessibilityLabel("needs attention")
                    }
                    if total > 0 { Text("\(total)").font(.caption).foregroundStyle(.green).monospacedDigit() }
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
                SidebarRowButton(tint: .orange, accessibilityLabel: "Sign in, \(identity.upn)", action: retry) {
                    if signingIn {
                        ProgressView().controlSize(.mini)
                    } else {
                        Image(systemName: "exclamationmark.triangle").font(.caption).frame(width: 12)
                    }
                    Text("Sign in").fontWeight(.semibold).lineLimit(1)
                }
                .background(Color.orange.opacity(0.16), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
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
            Image(systemName: "building.2").frame(width: 14)
            Text(tenant.displayName).lineLimit(1).truncationMode(.tail)
            Spacer(minLength: 0)
            switch mark {
            case .active(let n): Text("\(n)").foregroundStyle(selected ? Color.white : Color.green).monospacedDigit()
            case .error: Image(systemName: "exclamationmark.triangle").font(.caption).foregroundStyle(selected ? Color.white : Color.red)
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

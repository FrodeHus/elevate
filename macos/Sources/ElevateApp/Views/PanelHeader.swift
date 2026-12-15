import SwiftUI
import ElevateCore

/// The current destination and its actions. The app name stays in the sidebar.
struct PanelHeader: View {
    @Environment(AppModel.self) private var model
    @State private var confirmRemove = false

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 8) { title; Spacer(minLength: 8); actions }
            // Too narrow for both: the controls take a line of their own before a name is cut.
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 8) { title; Spacer(minLength: 0) }
                HStack(spacing: 8) { Spacer(minLength: 0); actions }
            }
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    /// Where you are: the tenant with its account, the profile, or the place's name.
    @ViewBuilder private var title: some View {
        if let key = tenantKey, let tenant = model.tenant(key) {
            tenantTitle(tenant)
        } else if case .profile(let id) = model.panelContent, let profile = model.profile(id: id) {
            profileTitle(profile)
        } else {
            VStack(alignment: .leading, spacing: 0) {
                Text(model.panelContent == .settings ? "Settings" : model.identities.isEmpty || model.startupError != nil ? "Elevate" : model.panelContent == .home ? "Active access" : "All tenants").font(.title2.bold())
                if model.panelContent == .home, !model.identities.isEmpty {
                    let n = model.totalActiveCount
                    let tenants = model.state.tenants.count { model.activeNowCount(in: $0.id) > 0 }
                    Text(n == 0 ? "No active assignments" : "\(n) active assignment\(n == 1 ? "" : "s") across \(tenants) tenant\(tenants == 1 ? "" : "s")")
                        .font(.callout).foregroundStyle(.secondary).lineLimit(1)
                }
                if let caption = model.branding?.headerCaption {
                    Text(caption)
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                }
            }
            if !model.isOnline {
                Text("offline").font(.caption2).foregroundStyle(.secondary)
                    .padding(.horizontal, 6).padding(.vertical, 1)
                    .background(.gray.opacity(0.25), in: Capsule())
                    .help("No network connection; refreshes and requests are paused")
            }
        }
    }

    /// What you can do here. Packages and Select carry their names: an icon alone did not say.
    private var actions: some View {
        HStack(spacing: 8) {
            if let key = tenantKey, let tenant = model.tenant(key) { tenantActions(tenant) }
            if model.panelContent.isRoleView {
                Toggle(isOn: Binding(get: { model.selectMode }, set: { model.selectMode = $0 })) {
                    Label("Select", systemImage: "checkmark.square").labelStyle(.titleAndIcon)
                }
                .toggleStyle(.button)
                .fixedSize()
                .help("Select several roles to activate together")
                .accessibilityLabel("Select roles")
            }
            Button { Task { await model.refreshAll(userInitiated: true) } } label: {
                // The spinner takes the icon's place while any tenant is being read, whichever view is showing.
                if model.busy.isEmpty { Image(systemName: "arrow.clockwise") } else { ProgressView().controlSize(.small) }
            }
                .keyboardShortcut("r")
                .help("Refresh (⌘R)")
                .accessibilityLabel(model.busy.isEmpty ? "Refresh" : "Refreshing")
                .disabled(!model.isOnline)
        }
    }

    /// The tenant a tenant view or its access packages belong to.
    private var tenantKey: TenantKey? {
        switch model.panelContent {
        case .tenant(let key), .accessPackages(let key), .requestPackage(let key, _): key
        default: nil
        }
    }

    private var showsAccessPackages: Bool { model.accessPackagesTenant != nil && tenantKey != nil }

    private func profileTitle(_ profile: ActivationProfile) -> some View {
        let tenants = Set(profile.entries.map(\.roleKey.tenantKey)).count
        let caption = profile.isSidebarFavorite ? "Favorite" : "Activation profile · \(ProfileSummary.caption(entries: profile.entries)) in \(tenants) tenant\(tenants == 1 ? "" : "s")"
        return HStack(spacing: 8) {
            if !profile.isSidebarFavorite { Image(systemName: "bolt").font(.title3).foregroundStyle(PanelTheme.profile) }
            VStack(alignment: .leading, spacing: 1) {
                Text(profile.name).font(.title3.bold()).lineLimit(1)
                HStack(spacing: 6) {
                    Text(caption).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    if model.settings.hotKeyProfileId == profile.id, let hotKey = model.settings.hotKey {
                        Text(hotKey.display).font(.caption2).padding(.horizontal, 5)
                            .background(.quaternary, in: RoundedRectangle(cornerRadius: 4))
                    }
                }
            }
            // A published profile is the organization's: no pin of its own, no delete.
            if profile.source != .managed {
                Button { model.setPinned(id: profile.id, !profile.pinned) } label: {
                    Image(systemName: profile.pinned ? "star.fill" : "star").foregroundStyle(profile.pinned ? Color.accentColor : .secondary)
                }
                .disabled(!profile.pinned && !model.canPinAnotherProfile)
                .help(profile.pinned ? "Unpin from panel" : "Pin to panel")
                .accessibilityLabel(profile.pinned ? "Unpin from panel" : "Pin to panel")
            }
            HeaderMenu(label: "Profile actions") { ProfileMenuItems(profile: profile) }
        }
    }

    private func tenantTitle(_ tenant: TenantContext) -> some View {
        HStack(spacing: 8) {
            if showsAccessPackages {
                // One step back, as Escape: request form to package list, package list to the role list.
                Button { model.handleEscape() } label: { Image(systemName: "chevron.left") }
                    .help("Back").accessibilityLabel("Back")
            }
            TenantMonogram(name: tenant.displayName, tenantId: tenant.id.tenantId, size: 30)
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 6) {
                    Text(tenant.displayName).font(.title3.bold()).lineLimit(1)
                    if tenant.source == .home { Label("Home", systemImage: "house").font(.caption2).fixedSize().padding(.horizontal, 5).padding(.vertical, 2).background(.quaternary, in: RoundedRectangle(cornerRadius: 4)) }
                }
                Text(model.identity(tenant.identityId)?.upn ?? tenant.identityId)
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
            }
        }
    }

    @ViewBuilder private func tenantActions(_ tenant: TenantContext) -> some View {
        // Only where the tenant offers access packages to this account.
        if tenant.accessPackagesAvailable == true && !showsAccessPackages {
            Button { model.openAccessPackages(tenant.id) } label: {
                Label("Packages", systemImage: "shippingbox").labelStyle(.titleAndIcon)
            }
            .fixedSize()
            .help("Access packages").accessibilityLabel("Access packages")
        }
        HeaderMenu(label: "Tenant actions") {
            TenantMenuItems(tenant: tenant, confirmRemove: $confirmRemove)
        }
        .removeTenantConfirmation(tenant, isPresented: $confirmRemove)
    }
}

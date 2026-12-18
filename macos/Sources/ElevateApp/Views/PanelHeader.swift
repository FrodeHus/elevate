import SwiftUI
import ElevateCore

/// The current destination and its actions. The app name stays in the sidebar.
struct PanelHeader: View {
    @Environment(AppModel.self) private var model
    @State private var confirmRemove = false
    @State private var showInfo = false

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
        .inlineConfirmation(
            "Discard selection?",
            message: "\(model.selectionCount) selected role\(model.selectionCount == 1 ? "" : "s") will be unchecked. Nothing is saved or activated.",
            confirmTitle: "Discard",
            isPresented: Binding(get: { model.confirmingDiscardSelection }, set: { model.confirmingDiscardSelection = $0 })
        ) { model.selectMode = false }
    }

    private func profilesTitle(_ page: ProfilesPage) -> String {
        switch page {
        case .library: "Profiles"
        case .new: "New profile"
        case .edit(let id):
            if model.addingProfileRoles { "Add roles" }
            else { model.profile(id: id)?.source == .managed ? (model.profile(id: id)?.name ?? "Profile") : "Edit profile" }
        }
    }

    /// Where you are: the tenant with its account, the profile, or the place's name.
    @ViewBuilder private var title: some View {
        if model.panelContent == .settings, model.resetReview != nil || model.transferPage != nil {
            backButton
            Text("General").font(.title3.bold()).lineLimit(1)
        } else if model.panelContent == .reviewSelection {
            backButton
            VStack(alignment: .leading, spacing: 0) {
                Text(model.selectionStep?.title ?? "Review selection").font(.title3.bold())
                Text(reviewCaption).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
        } else if case .knownRoles(let key) = model.panelContent {
            backButton
            VStack(alignment: .leading, spacing: 0) {
                Text("Known roles").font(.title3.bold()).lineLimit(1)
                Text(model.tenant(key)?.displayName ?? key.tenantId).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
        } else if case .profiles(let page) = model.panelContent {
            backButton
            VStack(alignment: .leading, spacing: 0) {
                Text(profilesTitle(page)).font(.title3.bold()).lineLimit(1)
                if case .edit(let id) = page, let profile = model.profile(id: id), model.addingProfileRoles || profile.source == .managed {
                    Text(model.addingProfileRoles ? profile.name : "Published by your organization")
                        .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
        } else if case .deactivateProfile(let id) = model.panelContent {
            backButton
            VStack(alignment: .leading, spacing: 0) {
                Text("Deactivate roles").font(.title3.bold()).lineLimit(1)
                Text(model.profile(id: id)?.name ?? "").font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
        } else if case .reviewRequest = model.panelContent {
            backButton
            Text(model.requestDecision.map { $0 ? "Approve request" : "Deny request" } ?? "Review request").font(.title3.bold()).lineLimit(1)
        } else if showsAccessPackages {
            backButton
            Text("Access packages").font(.title3.bold()).lineLimit(1)
        } else if let key = tenantKey, let tenant = model.tenant(key) {
            tenantTitle(tenant)
        } else if case .profile(let id) = model.panelContent, let profile = model.profile(id: id) {
            profileTitle(profile)
        } else {
            VStack(alignment: .leading, spacing: 0) {
                Text(model.panelContent == .settings ? model.settingsTitle : model.identities.isEmpty || model.startupError != nil ? "Elevate" : model.panelContent == .home ? "Active access" : "All tenants").font(.title2.bold())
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
    @ViewBuilder private var actions: some View {
        if model.selectMode && model.panelContent.isRoleView { selectActions } else { placeActions }
    }

    /// Select mode takes the place's own actions away: the count, Clear and Done are all there is to do.
    private var selectActions: some View {
        HStack(spacing: 8) {
            Text("\(model.selectionCount) selected").font(.callout).foregroundStyle(.secondary).fixedSize()
            Button("Clear") { model.selection.removeAll() }
                .panelBordered().disabled(model.selection.isEmpty)
                .help("Uncheck every role, in every tenant")
            Button("Done") { model.leaveSelectMode() }
                .panelProminent()
                .help("Leave select mode without saving or activating")
        }
    }

    /// One step back, as Escape: request form to package list, package list or review to the role list.
    private var backButton: some View {
        Button { model.handleEscape() } label: { Image(systemName: "chevron.left") }
            .help("Back").accessibilityLabel("Back")
    }

    private var reviewCaption: String {
        func count(_ n: Int, _ noun: String) -> String { "\(n) \(noun)\(n == 1 ? "" : "s")" }
        let keys = model.selection
        return [count(keys.count, "role"), count(Set(keys.map(\.tenantKey)).count, "tenant"), count(Set(keys.map(\.identityId)).count, "account")]
            .joined(separator: " · ")
    }

    private var placeActions: some View {
        HStack(spacing: 8) {
            if showsAccessPackages {
                Button { showInfo.toggle() } label: { Image(systemName: "info.circle") }
                    .help("About access packages").accessibilityLabel("About access packages")
                    .popover(isPresented: $showInfo, arrowEdge: .bottom) {
                        Text("Packages you can request through Entra entitlement management. Approvals and delivery happen in Entra.")
                            .font(.callout).fixedSize(horizontal: false, vertical: true).frame(width: 260).padding(12)
                    }
            }
            if let key = tenantKey, let tenant = model.tenant(key) { tenantActions(tenant) }
            // No accounts yet (the welcome): there is no list to select from.
            if model.panelContent.isRoleView && model.emptyPanel == nil {
                Toggle(isOn: Binding(get: { model.selectMode }, set: { model.selectMode = $0 })) {
                    Label("Select", systemImage: "checkmark.square").labelStyle(.titleAndIcon)
                }
                .toggleStyle(.button)
                .panelBordered()
                .fixedSize()
                .help("Select several roles to activate together")
                .accessibilityLabel("Select roles")
            }
            HStack(spacing: 8) {
            Button {
                // On the packages page the one Refresh reloads the packages, not the roles; on a tenant view, only that tenant.
                if showsAccessPackages { model.accessPackagesReload += 1 } else { Task { await model.refreshAll(userInitiated: true, only: tenantKey) } }
            } label: {
                // The spinner takes the icon's place while the tenant shown (or, elsewhere, any tenant) is being read.
                if refreshing { ProgressView().controlSize(.small) } else { Image(systemName: "arrow.clockwise") }
            }
                .keyboardShortcut("r")
                .help("Refresh (⌘R)")
                .accessibilityLabel(refreshing ? "Refreshing" : "Refresh")
                .disabled(!model.isOnline)
            // Last, as everywhere: the tenant's own actions.
            if let key = tenantKey, let tenant = model.tenant(key) {
                HeaderMenu(label: "Tenant actions") { TenantMenuItems(tenant: tenant, confirmRemove: $confirmRemove) }
                    .removeTenantConfirmation(tenant, isPresented: $confirmRemove)
            }
            }
            .utilityGroupChrome()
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
    private var refreshing: Bool {
        if showsAccessPackages, let tenantKey { return model.accessPackagesPolling.contains(tenantKey) }
        if let tenantKey { return model.busy.contains(tenantKey) }
        return !model.busy.isEmpty
    }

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
            TenantMonogram(name: tenant.displayName, tenantId: tenant.id.tenantId, size: 30, logo: tenant.logoURL, darkLogo: tenant.darkLogoURL)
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
            .panelBordered()
            .fixedSize()
            .help("Access packages").accessibilityLabel("Access packages")
        }
    }
}

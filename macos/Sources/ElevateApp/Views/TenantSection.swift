import SwiftUI
import ElevateCore

/// Pinned per-tenant header: one line with the tenant name, its status and the tenant menu. The
/// account is named once on its own row above; repeating it here read as noise.
struct TenantHeader: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext
    let identity: Identity
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var confirmRemove = false
    private var expanded: Bool { !model.collapsedTenants.contains(tenant.id) }

    // Counts the current tab's kinds only, so the number matches the rows under the header
    // (the tab labels carry the per-kind totals).
    private var activeCount: Int {
        model.roles(for: tenant.id, tab: model.panelTab).filter { model.assignment(for: $0.key)?.status == .active }.count
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 6) {
                // One plain button for chevron + name: a bare tap gesture next to a borderless Menu
                // loses to the menu's hit area, which stretches across the row.
                Button { withAnimation(reduceMotion ? nil : .snappy) { model.toggleTenant(tenant.id) } } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "chevron.right").rotationEffect(.degrees(expanded ? 90 : 0))
                            .font(.caption.weight(.semibold)).foregroundStyle(.secondary).frame(width: 12)
                        Text(tenant.displayName).font(.subheadline)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(expanded ? "Collapse tenant" : "Expand tenant")
                if tenant.source == .home { Text("home").font(.caption2).foregroundStyle(.secondary) }
                TenantPills(tenant: tenant)
                Spacer()
                // Secondary, not green: 10 pt green text fails contrast on the light ground, and the
                // green dots on the rows below already carry the colour.
                if activeCount > 0 { Text("\(activeCount) active").font(.caption).foregroundStyle(.secondary) }
                if tenant.accessPackagesAvailable == true {
                    Button { model.openAccessPackages(tenant.id) } label: {
                        Image(systemName: "shippingbox")
                    }
                    .buttonStyle(.bordered).controlSize(.small)
                    .help("Access packages")
                    .accessibilityLabel("Access packages")
                }
                HeaderMenu(label: "Tenant actions") {
                    TenantMenuItems(tenant: tenant, confirmRemove: $confirmRemove)
                }
            }
        }
        .pinnedHeaderChrome()
        .removeTenantConfirmation(tenant, isPresented: $confirmRemove)
    }
}

/// The rows for one tenant: its roles or an empty-state caption. Errors live in the header pill.
struct TenantRoles: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let tenant: TenantContext
    private var roles: [EligibleRole] { model.roles(for: tenant.id, tab: model.panelTab) }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if let reason = model.panelTab == .groups ? model.groupsUnavailableReason(for: tenant.id)
                : model.panelTab == .apps && model.appRolesRefused.contains(tenant.id) ? AppRoleProvider.refusedMessage : nil {
                Label(reason, systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.leading, PanelMetrics.roleInset).padding(.trailing, PanelMetrics.trailingInset).padding(.vertical, 6)
            } else if roles.isEmpty {
                HStack(spacing: 8) {
                    Text(emptyText).font(.caption).foregroundStyle(.secondary)
                    if tenant.discoveryMode == .manualRoles, model.panelTab != .apps {
                        // The fix for "No roles configured." should not hide two clicks away in the menu.
                        Button("Configure…") {
                            openWindow(value: PanelRoute.configureRoles(tenant.id))
                            NSApp.activate(ignoringOtherApps: true)
                        }
                        .buttonStyle(.borderless).controlSize(.small)
                    }
                }
                .padding(.leading, PanelMetrics.roleInset).padding(.vertical, 6)
            }
            if model.panelTab == .all {
                ForEach(PanelTab.categories, id: \.self) { tab in
                    let items = model.roles(for: tenant.id, tab: tab)
                    if !items.isEmpty {
                        category(tab, count: items.count)
                        if !model.isCategoryCollapsed(tab, in: tenant.id) { kindRows(tab) }
                    }
                }
            } else {
                kindRows(model.panelTab)
            }
        }
    }

    /// One kind's rows: the main list, then (if any role qualifies) its collapsed Rarely used row and,
    /// when open, those roles drawn exactly as the main ones are.
    @ViewBuilder private func kindRows(_ tab: PanelTab) -> some View {
        let (main, rare) = model.foldedRoles(for: tenant.id, tab: tab)
        rows(main, tab: tab)
        if !rare.isEmpty {
            rarelyUsedRow(tab, count: rare.count)
            if model.isRarelyUsedExpanded(tab, in: tenant.id) { rows(rare, tab: tab) }
        }
    }

    @ViewBuilder private func rows(_ roles: [EligibleRole], tab: PanelTab) -> some View {
        if tab == .azure {
            azureTreeRows(roles)
        } else {
            ForEach(roles) { role in RoleRow(role: role) }
        }
    }

    private func rarelyUsedRow(_ tab: PanelTab, count: Int) -> some View {
        let expanded = model.isRarelyUsedExpanded(tab, in: tenant.id)
        return Button { model.toggleRarelyUsed(tab, in: tenant.id) } label: {
            HStack(spacing: 7) {
                Image(systemName: expanded ? "chevron.down" : "chevron.right")
                    .font(.caption2.bold()).frame(width: 10)
                Text("Rarely used · \(count)")
                Spacer(minLength: 0)
            }
            .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            .padding(.leading, PanelMetrics.roleInset).padding(.vertical, 7)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Rarely used, \(count)")
        .accessibilityValue(expanded ? "Expanded" : "Collapsed")
        .accessibilityAddTraits(.isHeader)
    }

    private func category(_ tab: PanelTab, count: Int) -> some View {
        let (title, icon) = switch tab {
        case .roles: ("Entra roles", "person.badge.key")
        case .azure: ("Azure resources", "cloud")
        case .groups: ("Groups", "person.2")
        case .apps: ("Applications", "square.grid.2x2")
        case .all: ("All", "list.bullet")
        }
        let collapsed = model.isCategoryCollapsed(tab, in: tenant.id)
        return Button { model.toggleCategory(tab, in: tenant.id) } label: {
            HStack(spacing: 7) {
                if !model.isFiltering {
                    Image(systemName: collapsed ? "chevron.right" : "chevron.down")
                        .font(.caption2.bold()).frame(width: 10)
                }
                Image(systemName: icon).frame(width: 14)
                Text(title)
                Text("\(count)").monospacedDigit().padding(.horizontal, 6)
                    .background(.quaternary, in: Capsule())
                Spacer(minLength: 0)
            }
            .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            .padding(.horizontal, PanelMetrics.headerInset).padding(.vertical, 7)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(model.isFiltering)
        .overlay(alignment: .top) { Divider() }
        .accessibilityLabel("\(title), \(count)")
        .accessibilityValue(collapsed ? "Collapsed" : "Expanded")
        .accessibilityAddTraits(.isHeader)
    }

    /// What tells same-named subscriptions apart, by scope: the end of the ID, or all of it when two ends match.
    static func subscriptionIdentifiers(_ nodes: [ScopeNode]) -> [String: String] {
        let subscriptions = Dictionary(nodes.filter { $0.kind == .subscription && $0.displayName != nil }.map { ($0.scope, $0) },
                                       uniquingKeysWith: { first, _ in first }).values
        var identifiers: [String: String] = [:]
        for same in Dictionary(grouping: subscriptions, by: { $0.title.lowercased() }).values where same.count > 1 {
            let ends = Dictionary(grouping: same, by: { $0.name.suffix(8).lowercased() })
            for node in same {
                identifiers[node.scope] = ends[node.name.suffix(8).lowercased()]?.count == 1 ? String(node.name.suffix(8)) : node.name
            }
        }
        return identifiers
    }

    /// The Azure tab reads its scope strings as the hierarchy they are; the tree is
    /// flattened back into rows so it still lives in the panel's one list.
    @ViewBuilder private func azureTreeRows(_ roles: [EligibleRole]) -> some View {
        let entries = ScopeTree.flatten(model.azureTree(from: roles), isCollapsed: { model.isScopeCollapsed(tenant.id, $0) })
        let identifiers = Self.subscriptionIdentifiers(entries.map(\.node))
        ForEach(entries) { entry in
            let identifier = entry.node.kind == .subscription ? identifiers[entry.node.scope] : nil
            if let role = entry.role {
                let grouped = ScopeTree.isRendered(entry.node) && entry.node.kind == .subscription
                RoleRow(role: role, subscriptionHeader: grouped, subscriptionID: grouped ? nil : identifier)
                    .padding(.leading, PanelIndent.for(entry.depth))
            } else {
                ScopeRow(tenant: tenant, node: entry.node, depth: entry.depth, subscriptionID: identifier)
            }
        }
    }

    private var emptyText: String {
        switch (model.panelTab, tenant.discoveryMode) {
        case (.all, _): "No eligible roles or groups."
        case (.groups, _): "No eligible groups."
        case (.apps, _): "No eligible app roles."
        case (.azure, .manualRoles): "No roles configured."
        case (.azure, _): tenant.azureUnavailableReason ?? "No eligible Azure resource roles."
        case (.roles, .manualRoles): "No roles configured."
        case (.roles, .automatic):
            model.entraViewOnlyReason(for: tenant.id) != nil
                ? "This account supports Azure resource roles only; see the Azure tab."
                : "No eligible Entra roles."
        }
    }
}

/// The tenant's status: a "manual roles" pill (a mode, not a problem), then one glyph in place of a
/// run of pills for everything that limits this tenant — an informational `info.circle` for mere
/// capability limitations, or a red warning triangle when discovery/refresh actually failed — hover
/// for a summary, click for the full list — and a spinner while busy.
struct TenantPills: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext
    @State private var showingIssues = false

    private struct Issue: Identifiable { let title: String; let detail: String; var id: String { title } }

    private var issues: [Issue] {
        var out: [Issue] = []
        if let r = model.entraViewOnlyReason(for: tenant.id) { out.append(Issue(title: "Entra roles are view-only", detail: r)) }
        if let r = tenant.azureUnavailableReason { out.append(Issue(title: "Azure resource roles are off", detail: r)) }
        if let r = tenant.groupsUnavailableReason { out.append(Issue(title: "PIM for Groups is off", detail: r)) }
        if let e = model.tenantErrors[tenant.id] ?? tenant.lastDiscoveryError { out.append(Issue(title: "Discovery or refresh failed", detail: e)) }
        if model.tenantsAwaitingSignIn.contains(tenant.id) {
            out.append(Issue(title: "Sign-in needed to refresh",
                             detail: "The background refresh could not renew this tenant's sign-in silently, so no browser was opened. Press Refresh to sign in; the roles shown are from the last successful read."))
        }
        return out
    }
    private var hasError: Bool { (model.tenantErrors[tenant.id] ?? tenant.lastDiscoveryError) != nil }
    /// Not an error, but the rows shown may be stale until the user signs in, so it must not read as a quiet limitation.
    private var needsSignIn: Bool { model.tenantsAwaitingSignIn.contains(tenant.id) }

    var body: some View {
        if tenant.discoveryMode == .manualRoles {
            // Neutral: this is a mode the user chose, and orange beside the warning glyph read as a problem.
            Text("manual roles").font(.caption2).foregroundStyle(.secondary).padding(.horizontal, 5).padding(.vertical, 1)
                .background(.quaternary, in: Capsule())
                .help("Roles for this tenant are listed by hand; use the tenant menu to change them")
        }
        let issues = issues
        if !issues.isEmpty {
            Button { showingIssues.toggle() } label: {
                Image(systemName: hasError || needsSignIn ? "exclamationmark.triangle.fill" : "info.circle")
                    .font(.caption).foregroundStyle(hasError ? .red : needsSignIn ? .orange : .secondary)
                    .frame(width: 16, height: 16).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(issues.map(\.title).joined(separator: "\n"))
            .accessibilityLabel(hasError
                ? (issues.count == 1 ? "1 error" : "\(issues.count) errors")
                : needsSignIn ? "Sign-in needed"
                : (issues.count == 1 ? "1 limitation" : "\(issues.count) limitations"))
            .popover(isPresented: $showingIssues, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 10) {
                    ForEach(issues) { issue in
                        VStack(alignment: .leading, spacing: 2) {
                            Text(issue.title).font(.subheadline.weight(.semibold))
                            Text(issue.detail).font(.caption).foregroundStyle(.secondary)
                                .textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
                .padding(12).frame(width: 320, alignment: .leading)
            }
        }
        if model.busy.contains(tenant.id) { ProgressView().controlSize(.mini) }
    }
}

/// Menu entries that act on one tenant; shared by the tenant header and the single-tenant account row.
/// "Remove tenant" only raises `confirmRemove`: a dialog cannot be presented from inside a menu,
/// so the header that owns the menu attaches `removeTenantConfirmation`.
struct TenantMenuItems: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let tenant: TenantContext
    @Binding var confirmRemove: Bool
    var body: some View {
        if tenant.accessPackagesAvailable == true {
            Button("Access packages…") { model.openAccessPackages(tenant.id) }
        }
        Button("Configure known PIM roles…") {
            openWindow(value: PanelRoute.configureRoles(tenant.id))
            NSApp.activate(ignoringOtherApps: true)
        }
        Button("Retry discovery") { Task { await model.retryDiscovery(tenant.id) } }
        // Each portal opens in this tenant; the browser session picks the account.
        Menu("Open…") {
            ForEach(AdminPortal.allCases, id: \.self) { portal in
                Button(portal.title) { NSWorkspace.shared.open(portal.url(tenantId: tenant.tenantId)) }
            }
        }
        // Offered for every Entra-app-registration account, not only after discovery fell back:
        // an administrator may need to re-consent after a scope is added, before anything fails.
        if let url = model.adminConsentURL(identityId: tenant.identityId, tenantId: tenant.tenantId) {
            Button("Open admin consent link…") { NSWorkspace.shared.open(url) }
        }
        Divider()
        if model.isPinnedTenant(tenant.id) {
            // A pinned tenant would only come back on the next launch; the menu says so rather
            // than offering a removal that does nothing.
            Text("Pinned by your organization").disabled(true)
        } else {
            Button("Remove tenant…", role: .destructive) { confirmRemove = true }
                .disabled(tenant.source == .home)
        }
    }
}

extension View {
    /// Confirms removing `tenant`, naming what goes with it. Removal cannot be undone.
    func removeTenantConfirmation(_ tenant: TenantContext, isPresented: Binding<Bool>) -> some View {
        modifier(RemoveTenantConfirmation(tenant: tenant, isPresented: isPresented))
    }
}

private struct RemoveTenantConfirmation: ViewModifier {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext
    @Binding var isPresented: Bool

    func body(content: Content) -> some View {
        // A `confirmationDialog` here would open its own window and take key focus from the
        // MenuBarExtra panel, which then dismisses itself before the click lands; the inline card
        // stays inside the panel's own window.
        content.inlineConfirmation(
            "Remove \(tenant.displayName)?",
            message: "Its roles, configured PIM roles and profile entries are removed from Elevate. Active assignments in Entra are not changed. You can add the tenant again later.",
            confirmTitle: "Remove tenant",
            isPresented: $isPresented
        ) {
            model.removeTenant(tenant.id)
        }
    }
}

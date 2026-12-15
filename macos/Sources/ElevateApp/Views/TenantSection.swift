import SwiftUI
import ElevateCore

/// The heading over one tenant's rows in All tenants: its monogram, name and account on one line,
/// then its status, active count and menu. Pinned while its rows scroll.
struct TenantHeader: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantContext
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var confirmRemove = false
    /// Something narrowing the list shows every match, whatever was collapsed.
    private var expanded: Bool { model.isNarrowing || !model.collapsedTenants.contains(tenant.id) }
    private var account: String { model.identity(tenant.identityId)?.upn ?? tenant.identityId }

    var body: some View {
        // The current tab's kinds only, so the numbers match the rows under the heading.
        let counts = model.rowCounts(model.roles(for: tenant.id, tab: model.panelTab))
        HStack(spacing: 8) {
            // One plain button for the whole title: a bare tap gesture next to a borderless Menu
            // loses to the menu's hit area, which stretches across the row.
            Button { withAnimation(reduceMotion ? nil : .snappy) { model.toggleTenant(tenant.id) } } label: {
                HStack(spacing: 8) {
                    TenantMonogram(name: tenant.displayName, tenantId: tenant.tenantId, size: 22)
                    Text(tenant.displayName).font(.headline).lineLimit(1).layoutPriority(1)
                    Text("·").foregroundStyle(.tertiary)
                    Text(account).font(.callout).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(model.isNarrowing)
            .accessibilityLabel("\(tenant.displayName), \(account), \(counts.rows) roles, \(counts.active) active")
            .accessibilityValue(expanded ? "Expanded" : "Collapsed")
            .accessibilityAddTraits(.isHeader)
            TenantPills(tenant: tenant)
            Spacer(minLength: 4)
            if counts.active > 0 {
                Text("\(counts.active) active").font(.caption.weight(.medium)).foregroundStyle(PanelTheme.active).fixedSize()
            }
            Text("\(counts.rows)").font(.caption.monospacedDigit()).foregroundStyle(.secondary).fixedSize()
            if tenant.accessPackagesAvailable == true {
                Button { model.openAccessPackages(tenant.id) } label: { Image(systemName: "shippingbox") }
                    .buttonStyle(.borderless).help("Access packages").accessibilityLabel("Access packages, \(tenant.displayName)")
            }
            HeaderMenu(label: "Tenant actions") { TenantMenuItems(tenant: tenant, confirmRemove: $confirmRemove) }
            Image(systemName: "chevron.right").rotationEffect(.degrees(expanded ? 90 : 0))
                .font(.caption.weight(.semibold)).foregroundStyle(.secondary).frame(width: 12)
                .accessibilityHidden(true)
        }
        .padding(.horizontal, 12).padding(.vertical, 7)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(PanelTheme.surface)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1) }
        .removeTenantConfirmation(tenant, isPresented: $confirmRemove)
    }
}

/// The rows for one tenant: its categories, scope headings and role lines, or what to say when
/// there are none. In a tenant's own view the top scopes are sections, so the subscription a row
/// belongs to stays pinned above it; under a pinned tenant heading the rows name it themselves.
struct TenantRoles: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let tenant: TenantContext
    var pinsScopes = false
    private var roles: [EligibleRole] { model.roles(for: tenant.id, tab: model.panelTab) }

    var body: some View {
        if let reason = model.panelTab == .groups ? model.groupsUnavailableReason(for: tenant.id)
            : model.panelTab == .apps && model.appRolesRefused.contains(tenant.id) ? AppRoleProvider.refusedMessage : nil {
            Label(reason, systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.leading, PanelMetrics.roleInset).padding(.trailing, PanelMetrics.trailingInset).padding(.vertical, 6)
        } else if roles.isEmpty {
            HStack(spacing: 8) {
                Text(emptyText).font(.caption).foregroundStyle(.secondary)
                if tenant.discoveryMode == .manualRoles, model.panelTab != .apps, !model.isNarrowing {
                    // The fix for "No roles configured." should not hide two clicks away in the menu.
                    Button("Configure…") {
                        openWindow(value: PanelRoute.configureRoles(tenant.id))
                        NSApp.activate(ignoringOtherApps: true)
                    }
                    .buttonStyle(.borderless).controlSize(.small)
                }
            }
            .padding(.leading, PanelMetrics.roleInset).padding(.vertical, 8)
        }
        if model.panelTab == .all {
            ForEach(PanelTab.categories, id: \.self) { tab in
                let items = model.roles(for: tenant.id, tab: tab)
                if !items.isEmpty {
                    category(tab, items: items)
                    if !model.isCategoryCollapsed(tab, in: tenant.id) { kindRows(tab) }
                }
            }
        } else {
            // A dedicated tab says its kind once, in the tab itself.
            kindRows(model.panelTab)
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
            ForEach(roles) { role in lines(role) }
        }
    }

    /// One line per assignment instance in the role's place, or the eligibility itself.
    @ViewBuilder private func lines(_ role: EligibleRole, parent: String? = nil, underHeading: Bool = false, subscriptionID: String? = nil) -> some View {
        let rows = model.rows(for: role)
        ForEach(rows) { row in
            RoleRow(row: row, parent: parent, underHeading: underHeading, subscriptionID: subscriptionID, isFirst: row.id == rows.first?.id)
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

    private func category(_ tab: PanelTab, items: [EligibleRole]) -> some View {
        let (title, icon) = switch tab {
        case .roles: ("Entra roles", "person.2")
        case .azure: ("Azure resources", "cube.transparent")
        case .groups: ("Groups", "person.3")
        case .apps: ("Applications", "square.grid.2x2")
        case .all: ("All", "list.bullet")
        }
        let collapsed = model.isCategoryCollapsed(tab, in: tenant.id)
        let counts = model.rowCounts(items)
        // The Azure category says how many subscriptions its matches are spread over.
        let subscriptions = tab == .azure ? model.azureTree(from: items).count { $0.kind == .subscription } : 0
        var summary = "\(counts.rows)"
        if subscriptions > 0 { summary += " in \(subscriptions) subscription\(subscriptions == 1 ? "" : "s")" }
        return Button { model.toggleCategory(tab, in: tenant.id) } label: {
            HStack(spacing: 7) {
                Image(systemName: collapsed ? "chevron.right" : "chevron.down").font(.caption2.bold()).frame(width: 10)
                    .opacity(model.isFiltering ? 0.35 : 1)
                Image(systemName: icon).frame(width: 18)
                Text(title).foregroundStyle(.primary)
                Text(summary).monospacedDigit().font(.caption)
                if counts.active > 0 { Text("\(counts.active) active").font(.caption).foregroundStyle(PanelTheme.active) }
                Spacer(minLength: 0)
            }
            .font(.callout.weight(.semibold)).foregroundStyle(.secondary)
            .padding(.horizontal, 10).padding(.vertical, 6)
            .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(model.isFiltering)
        .padding(.horizontal, 8).padding(.top, 6).padding(.bottom, 2)
        .accessibilityLabel("\(title), \(summary)\(counts.active > 0 ? ", \(counts.active) active" : "")")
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

    /// A top scope and everything the tree draws beneath it.
    private struct ScopeGroup: Identifiable {
        let head: ScopeTreeEntry
        var rest: [ScopeTreeEntry] = []
        var id: String { head.id }
    }

    /// The Azure rows read their scope strings as the hierarchy they are, on the All tab and the
    /// Azure tab alike; the tree is flattened back into rows so it still lives in the panel's one list.
    @ViewBuilder private func azureTreeRows(_ roles: [EligibleRole]) -> some View {
        let tree = model.azureTree(from: roles)
        let entries = ScopeTree.flatten(tree, isCollapsed: { model.isScopeCollapsed(tenant.id, $0) })
        let identifiers = Self.subscriptionIdentifiers(entries.map(\.node))
        let groups = entries.reduce(into: [ScopeGroup]()) { groups, entry in
            if entry.depth == 0 || groups.isEmpty { groups.append(ScopeGroup(head: entry)) } else { groups[groups.count - 1].rest.append(entry) }
        }
        ForEach(groups) { group in
            if pinsScopes, group.head.isScope {
                Section {
                    ForEach(group.rest) { treeRow($0, identifiers: identifiers, headingPinned: true) }
                } header: {
                    treeRow(group.head, identifiers: identifiers, headingPinned: true)
                }
            } else {
                treeRow(group.head, identifiers: identifiers, headingPinned: false)
                ForEach(group.rest) { treeRow($0, identifiers: identifiers, headingPinned: false) }
            }
        }
    }

    @ViewBuilder private func treeRow(_ entry: ScopeTreeEntry, identifiers: [String: String], headingPinned: Bool) -> some View {
        let identifier = entry.node.kind == .subscription ? identifiers[entry.node.scope] : nil
        if let role = entry.role {
            // On its own subscription, under that subscription's heading: the name is right above.
            let own = entry.node.kind == .subscription
            // A pinned heading names the subscription for everything beneath it; otherwise the row does.
            let parent = own || headingPinned ? nil : model.subscriptionName(for: role.key)
            lines(role, parent: parent, underHeading: own && headingPinned, subscriptionID: own && !headingPinned ? identifier : nil)
                .padding(.leading, PanelIndent.for(entry.depth))
        } else {
            let counts = model.rowCounts(entry.node.allRoles)
            ScopeRow(tenant: tenant, node: entry.node, depth: entry.depth, subscriptionID: identifier, rows: counts.rows, active: counts.active)
        }
    }

    private var emptyText: String {
        if model.isNarrowing { return "No matches." }
        // Never "no roles" for a tenant that has not been read yet.
        switch model.rolesState(for: tenant.id).body {
        case .checking: return "Checking your roles…"
        case .notChecked: return "Roles not checked yet."
        default: break
        }
        return switch (model.panelTab, tenant.discoveryMode) {
        case (.all, _): "No roles or groups."
        case (.groups, _): "No groups."
        case (.apps, _): "No app roles."
        case (.azure, .manualRoles): "No roles configured."
        case (.azure, _): tenant.azureUnavailableReason ?? "No Azure resource roles."
        case (.roles, .manualRoles): "No roles configured."
        case (.roles, .automatic):
            model.entraViewOnlyReason(for: tenant.id) != nil
                ? "This account supports Azure resource roles only; see the Azure tab."
                : "No Entra roles."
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
                    .font(.caption).foregroundStyle(hasError ? PanelTheme.danger : needsSignIn ? PanelTheme.attention : .secondary)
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
        let account = model.identity(tenant.identityId)?.upn ?? tenant.identityId
        let entries = model.localEntries { $0 == tenant.id }.map { ", with \($0)" } ?? ""
        content.inlineConfirmation(
            "Remove \(tenant.displayName) from \(account)?",
            message: "Elevate forgets this tenant for \(account)\(entries). This does not end active access: deactivate it under Active access first. The account stays signed in, and you can add the tenant again later.",
            confirmTitle: "Remove tenant",
            isPresented: $isPresented,
            linksActiveAccess: true
        ) {
            model.removeTenant(tenant.id)
        }
    }
}

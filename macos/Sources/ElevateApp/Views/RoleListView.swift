import SwiftUI
import AppKit
import ElevateCore

/// The browse list: every account and tenant (`tenant == nil`) under one heading each, or one
/// tenant's rows under the page header. Eligible and active rows share the list; nothing is
/// repeated in a block above it.
struct RoleListView: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantKey?
    @State private var listGeneration = 0

    var body: some View {
        // Keep the viewport independent of the lazy stack's changing height estimates.
        // Feeding those measurements back into the menu window can trigger layout during scrolling.
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: [.sectionHeaders]) {
                    if let tenant { tenantContent(tenant) } else { allTenantsContent }
                }
            }
            .frame(minHeight: 44, maxHeight: .infinity)
            // The lazy stack can come back from display sleep with no rows realised, and its height depends on them.
            .id(listGeneration)
            .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.screensDidWakeNotification)) { _ in listGeneration += 1 }
            .onChange(of: model.highlightedRole) { _, key in if let key { proxy.scrollTo(key) } }
            // After this pass, when the card exists. No anchor: scroll only as far as needed.
            .onChange(of: model.expandedActivation) { _, host in
                if let host { DispatchQueue.main.async { proxy.scrollTo(host) } }
            }
        }
    }

    private var selectRolesHint: some View {
        HStack(spacing: 8) {
            Text("Activate the same roles often? Select them and save a profile to run with one click.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            Button("Select roles") { model.selectMode = true }.controlSize(.small)
        }
        .padding(.horizontal, 12).padding(.vertical, 8)
    }

    /// Nothing passes the filters. Says which ones are set, and puts everything back in one press:
    /// the list never widens by itself.
    private var noMatches: some View {
        var set: [String] = []
        if model.isFiltering { set.append("“\(model.searchQuery.trimmingCharacters(in: .whitespaces))”") }
        if model.panelTab != .all { set.append(model.panelTab.title) }
        if model.statusFilter != .all { set.append("Status: \(model.statusFilter.rawValue)") }
        if model.subscriptionFilter != nil { set.append("one subscription") }
        return VStack(alignment: .leading, spacing: 6) {
            Text("No roles match").font(.headline)
            Text(set.isEmpty ? "Nothing to show here." : "Filtered by \(set.joined(separator: ", ")).")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Button("Reset filters") { model.resetFilters() }.controlSize(.small)
                .help("All kinds, every status, all subscriptions and an empty search, here")
        }
        .padding(12)
    }

    @ViewBuilder private var allTenantsContent: some View {
        let tenants = model.listTenants
        if tenants.isEmpty, model.isNarrowing || model.panelTab != .all { noMatches }
        ForEach(tenants) { tenant in
            Section {
                if model.isNarrowing || !model.collapsedTenants.contains(tenant.id) { TenantRoles(tenant: tenant) }
            } header: {
                TenantHeader(tenant: tenant)
            }
        }
        if model.homeIsEmpty && !model.isNarrowing && !model.selectMode && model.profiles.isEmpty { selectRolesHint }
    }

    @ViewBuilder private func tenantContent(_ key: TenantKey) -> some View {
        // Decisions waiting on this user stay; the tenant's active rows are in the list below.
        TenantReviewSummary(tenant: key)
        if let context = model.tenant(key) {
            let others = model.otherTenantMatchCount
            let status = model.rolesState(for: key)
            TenantRolesBanner(tenant: key)
            // A manual-roles tenant keeps its own "No roles configured." and its Configure button.
            if let body = status.body, !(body == .noRoles && context.discoveryMode == .manualRoles) {
                TenantRolesBody(tenant: context, state: body)
            } else if model.isNarrowing && model.listTenants.isEmpty {
                noMatches
            } else {
                TenantRoles(tenant: context, pinsScopes: true)
            }
            if others > 0 {
                Button { model.searchAllTenants() } label: {
                    Text("\(others) more in other tenants").font(.caption)
                        .padding(.leading, PanelMetrics.roleInset).padding(.vertical, 6)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain).foregroundStyle(.tint)
            }
        }
    }
}

/// Kind, status and (on Azure) subscription: fixed above the list, never scrolled away. Kind is a
/// segmented control; Status is one labelled dropdown; the subscription picker exists only where
/// it applies.
struct PanelFilterBar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Group {
            if model.panelTab == .azure {
                VStack(spacing: 6) {
                    kinds
                    HStack(spacing: 8) { SubscriptionPicker().frame(maxWidth: .infinity, alignment: .leading); status }
                }
            } else {
                // Narrow: Status moves to a second line rather than squeezing the segments.
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 8) { kinds.frame(minWidth: 280); status }
                    VStack(alignment: .trailing, spacing: 6) { kinds; status }
                }
            }
        }
        .padding(.horizontal, 12).padding(.bottom, 8)
    }

    private var kinds: some View {
        Picker("Kind", selection: Binding(get: { model.panelTab }, set: { model.panelTab = $0 })) {
            // No counts in the segments: a number made them change width with every activation.
            ForEach(PanelTab.allCases, id: \.self) { tab in Text(tab.title).tag(tab) }
        }
        .pickerStyle(.segmented)
        .labelsHidden()
    }

    private var status: some View {
        Menu {
            Picker("Status", selection: Binding(get: { model.statusFilter }, set: { model.statusFilter = $0 })) {
                ForEach(StatusFilter.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }
            .pickerStyle(.inline).labelsHidden()
        } label: {
            Text("Status: \(model.statusFilter.rawValue)")
        }
        .fixedSize()
        .accessibilityLabel("Status")
        .accessibilityValue(model.statusFilter.rawValue)
        .help("All shows eligible and active roles together")
    }
}

/// The Azure tab's subscription choice. A choice is an account, a tenant and a subscription id;
/// names are only what is shown, with the id beside any name that occurs twice. With many
/// subscriptions the search field leads.
struct SubscriptionPicker: View {
    @Environment(AppModel.self) private var model
    @State private var open = false
    @State private var query = ""
    @FocusState private var searchFocused: Bool

    var body: some View {
        let groups = model.subscriptionChoices
        let all = groups.flatMap(\.subscriptions)
        let labels = AppModel.subscriptionLabels(all)
        let current = model.subscriptionFilter.flatMap { labels[$0] }
        Button { open.toggle() } label: {
            HStack(spacing: 6) {
                Text(current ?? "All subscriptions").lineLimit(1).truncationMode(.middle)
                Spacer(minLength: 4)
                Image(systemName: "chevron.down").font(.caption2.weight(.semibold)).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity)
        }
        .disabled(all.isEmpty)
        .accessibilityLabel("Subscription")
        .accessibilityValue(current ?? "All subscriptions")
        .popover(isPresented: $open, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 0) {
                if all.count > 10 {
                    TextField("Search \(all.count) subscriptions", text: $query)
                        .textFieldStyle(.roundedBorder).focused($searchFocused).padding(8)
                        .onAppear { searchFocused = true }
                }
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        if !PanelFilter.isActive(query) {
                            choice("All subscriptions", detail: "Includes management groups and other scopes", selected: model.subscriptionFilter == nil) {
                                model.subscriptionFilter = nil
                            }
                        }
                        ForEach(groups, id: \.tenant.id) { group in
                            let shown = group.subscriptions.filter { s in
                                PanelFilter.matches(query: query, text: s.title) || PanelFilter.matches(query: query, text: s.subscriptionId)
                            }
                            if !shown.isEmpty {
                                // In All tenants the same pair that heads the list heads the choices.
                                if model.scopeTenant == nil {
                                    Text("\(group.tenant.displayName) · \(model.identity(group.tenant.identityId)?.upn ?? group.tenant.identityId)")
                                        .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                                        .padding(.horizontal, 10).padding(.top, 8).padding(.bottom, 2)
                                }
                                ForEach(shown) { s in
                                    choice(labels[s.choice] ?? s.title, detail: s.name == nil ? nil : s.subscriptionId, selected: model.subscriptionFilter == s.choice) {
                                        model.subscriptionFilter = s.choice
                                    }
                                }
                            }
                        }
                    }
                    .padding(.vertical, 4)
                }
                .frame(maxHeight: 320)
            }
            .frame(width: 320)
        }
    }

    private func choice(_ title: String, detail: String?, selected: Bool, action: @escaping () -> Void) -> some View {
        Button {
            action()
            open = false
            query = ""
        } label: {
            HStack(spacing: 6) {
                Image(systemName: "checkmark").font(.caption.weight(.semibold)).opacity(selected ? 1 : 0).frame(width: 12)
                VStack(alignment: .leading, spacing: 0) {
                    Text(title).lineLimit(1).truncationMode(.middle)
                    if let detail { Text(detail).font(.caption2).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle) }
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10).padding(.vertical, 4)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(detail.map { "\(title), \($0)" } ?? title)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

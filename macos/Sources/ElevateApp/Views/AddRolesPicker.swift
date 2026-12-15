import SwiftUI
import ElevateCore

/// Picks eligible roles from every account and tenant to add to a profile. Roles the profile
/// already holds are listed but disabled, so a search that finds nothing new says why.
struct AddRolesPicker: View {
    @Environment(AppModel.self) private var model
    let profile: ActivationProfile
    let onAdd: ([RoleKey]) -> Void
    @State private var query = ""
    @State private var kind: RoleScopeKind?
    @State private var picked: Set<RoleKey> = []
    @FocusState private var searchFocused: Bool

    private var inProfile: Set<RoleKey> { Set(profile.entries.map(\.roleKey)) }

    /// Tenants in panel order, each with the roles that pass the kind and search filters.
    private struct Group: Identifiable {
        let tenant: TenantContext
        let roles: [EligibleRole]
        var id: TenantKey { tenant.id }
    }

    private var groups: [Group] {
        var out: [Group] = []
        for identity in model.identities {
            for tenant in model.tenants(for: identity.id) {
                let roles = model.roles(for: tenant.id)
                    .filter { kind == nil || $0.key.scope.kind == kind }
                    .filter { PanelFilter.matches(query: query, role: $0, tenantName: tenant.displayName, upn: identity.upn,
                                                  extra: [model.subscriptionName(for: $0.key) ?? ""]) }
                    .sorted { ($0.key.scope.kind.rawValue, $0.displayName) < ($1.key.scope.kind.rawValue, $1.displayName) }
                if !roles.isEmpty || model.busy.contains(tenant.id) { out.append(Group(tenant: tenant, roles: roles)) }
            }
        }
        return out
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 8) {
                VStack(alignment: .leading, spacing: 1) {
                    Text("Add roles").font(.headline)
                    Text(profile.name).font(.subheadline).foregroundStyle(.secondary)
                }
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search roles, tenants or subscriptions", text: $query).textFieldStyle(.plain).focused($searchFocused)
                }
                Picker("", selection: $kind) {
                    Text("All").tag(RoleScopeKind?.none)
                    Text("Entra").tag(RoleScopeKind?.some(.entraDirectory))
                    Text("Azure").tag(RoleScopeKind?.some(.azureResource))
                    Text("Groups").tag(RoleScopeKind?.some(.group))
                    Text("Apps").tag(RoleScopeKind?.some(.appRole))
                }
                .pickerStyle(.segmented).labelsHidden().controlSize(.small)
            }
            .padding(10)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    let groups = groups
                    if groups.isEmpty {
                        Text(query.isEmpty ? "No eligible roles loaded yet. Refresh the panel and try again." : "No matches")
                            .font(.caption).foregroundStyle(.secondary).padding(10)
                    }
                    ForEach(groups) { group in
                        TenantGroup(tenantKey: group.tenant.id) {
                            if model.busy.contains(group.tenant.id) {
                                HStack(spacing: 6) { ProgressView().controlSize(.mini); Text("loading…").font(.caption).foregroundStyle(.secondary) }
                            }
                            ForEach(group.roles) { role in row(role) }
                        }
                    }
                }
                .padding(8)
            }
            .frame(height: 300)
            Divider()
            HStack {
                // Checked roles stay checked while a search hides them, so the count covers them all.
                Text("\(picked.count) selected").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Cancel") { onAdd([]) }.keyboardShortcut(.cancelAction)
                Button(picked.isEmpty ? "Add roles" : "Add \(Plural.count(picked.count, "role"))") { onAdd(Array(picked)) }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
                    .disabled(picked.isEmpty)
            }
            .padding(10)
        }
        .frame(width: 440)
        .onAppear { searchFocused = true }
    }

    private func row(_ role: EligibleRole) -> some View {
        let key = role.key
        let already = inProfile.contains(key)
        let viewOnly = key.scope.kind == .entraDirectory ? model.entraViewOnlyReason(for: key.tenantKey) : nil
        return HStack(spacing: 8) {
            Toggle(isOn: Binding(get: { already || picked.contains(key) },
                                 set: { on in if on { picked.insert(key) } else { picked.remove(key) } })) {
                VStack(alignment: .leading, spacing: 1) {
                    RoleNameLabel(role.displayName, isPrivileged: model.isPrivileged(role.key))
                    Text(RoleCaption.text(role: role, parent: model.subscriptionName(for: key)))
                        .font(.caption).foregroundStyle(.secondary).lineLimit(2)
                }
            }
            .disabled(already || viewOnly != nil)
            .help(viewOnly ?? "")
            Spacer()
            // An active role is still a fine thing to add: the profile is a selection, not access.
            if already {
                Text("Already included").font(.caption).foregroundStyle(.secondary)
            } else if let status = ProfileRowStatus.text(model.active[key]) {
                Text(status.text).font(.caption.weight(.medium)).foregroundStyle(status.color)
            } else if let notes = PolicyNotes.caption(for: role.policy) {
                Text(notes).font(.caption2).foregroundStyle(.secondary)
            }
        }
    }
}

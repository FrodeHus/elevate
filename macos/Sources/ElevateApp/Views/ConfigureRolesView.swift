import SwiftUI
import ElevateCore

struct ConfigureRolesView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    let tenantKey: TenantKey

    @State private var catalogue: [CatalogueRole] = []
    @State private var catalogueError: String?
    @State private var search = ""
    @State private var selectedEntra: Set<String> = []          // template ids
    @State private var azure: [AzureRow] = []
    @State private var groups: [GroupRow] = []

    struct AzureRow: Identifiable { let id = UUID(); var scope = ""; var roleName = "Contributor" }
    struct GroupRow: Identifiable { let id = UUID(); var groupId = ""; var displayName = ""; var access: GroupAccess = .member }

    static let azureRoleNames = ["Owner", "Contributor", "Reader", "User Access Administrator", "Key Vault Administrator", "Storage Blob Data Contributor"]

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Roles you believe you are eligible for. They are unverified until Entra confirms them: activation is still validated there.").font(.caption).foregroundStyle(.secondary)
            TabView {
                entraTab.padding(8).tabItem { Text("Entra roles") }
                azureTab.padding(8).tabItem { Text("Azure resources") }
                groupsTab.padding(8).tabItem { Text("Groups") }
            }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Save") { save() }.keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
            }
        }
        .padding(16)
        .frame(width: 560, height: 520)
        .navigationTitle("Known PIM roles in \(model.tenant(tenantKey)?.displayName ?? tenantKey.tenantId)")
        .onAppear(perform: load)
    }

    private var entraTab: some View {
        VStack {
            TextField("Search roles", text: $search)
            if let catalogueError {
                Text(catalogueError).font(.caption).foregroundStyle(.red)
            }
            List(filtered) { role in
                Toggle(isOn: Binding(get: { selectedEntra.contains(role.templateId) },
                                     set: { on in if on { selectedEntra.insert(role.templateId) } else { selectedEntra.remove(role.templateId) } })) {
                    VStack(alignment: .leading) {
                        HStack { Text(role.displayName); if role.isPrivileged { StatusPill(text: "privileged", help: "Microsoft classes this role as privileged") } }
                        Text(role.description).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                    }
                }
            }
        }
    }

    private var filtered: [CatalogueRole] {
        search.isEmpty ? catalogue : catalogue.filter { $0.displayName.localizedCaseInsensitiveContains(search) }
    }

    private var azureTab: some View {
        VStack(alignment: .leading) {
            Text("Scope is the full resource id, e.g. /subscriptions/<id> or /subscriptions/<id>/resourceGroups/<name>.").font(.caption).foregroundStyle(.secondary)
            List($azure) { $row in
                HStack {
                    TextField("Scope", text: $row.scope)
                    TextField("Role name", text: $row.roleName).frame(width: 190)
                    Menu {
                        ForEach(Self.azureRoleNames, id: \.self) { name in
                            Button(name) { $row.roleName.wrappedValue = name }
                        }
                    } label: { Image(systemName: "chevron.down") }
                        .menuStyle(.borderlessButton)
                        .fixedSize()
                        .accessibilityLabel("Suggested roles")
                    Button { azure.removeAll { $0.id == row.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless)
                        .accessibilityLabel("Remove row")
                }
            }
            Button("Add row") { azure.append(AzureRow()) }
        }
    }

    private var groupsTab: some View {
        VStack(alignment: .leading) {
            List($groups) { $row in
                HStack {
                    TextField("Group id", text: $row.groupId)
                    TextField("Display name", text: $row.displayName)
                    Picker("", selection: $row.access) { Text("Member").tag(GroupAccess.member); Text("Owner").tag(GroupAccess.owner) }.frame(width: 110)
                    Button { groups.removeAll { $0.id == row.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless)
                        .accessibilityLabel("Remove row")
                }
            }
            Button("Add row") { groups.append(GroupRow()) }
            Text("The group id is the group's object id in Entra ID.").font(.caption2).foregroundStyle(.secondary)
        }
    }

    private func load() {
        do {
            catalogue = try RoleCatalogue.entraBuiltInRoles()
        } catch {
            catalogue = []
            catalogueError = "Could not load the built-in role catalogue: \(error.localizedDescription)"
        }
        for m in model.manualRoles(for: tenantKey) {
            switch m.scope {
            case .entraDirectory(let id, _): selectedEntra.insert(id)
            case .azureResource(let scope, let roleDefinitionId): azure.append(AzureRow(scope: scope, roleName: roleDefinitionId))
            case .group(let gid, let access): groups.append(GroupRow(groupId: gid, displayName: m.displayName, access: access))
            case .appRole: break   // app roles are discovered, never configured by hand
            }
        }
    }

    private func save() {
        var manual: [ManualRole] = []
        let existingEntra = model.manualRoles(for: tenantKey).reduce(into: [String: String]()) { dict, role in
            if case .entraDirectory(let id, _) = role.scope { dict[id] = role.displayName }
        }
        for templateId in selectedEntra {
            let displayName = catalogue.first { $0.templateId == templateId }?.displayName
                ?? existingEntra[templateId]
                ?? templateId
            manual.append(ManualRole(tenantKey: tenantKey, scope: .entraDirectory(roleDefinitionId: templateId, directoryScopeId: "/"), displayName: displayName))
        }
        for row in azure {
            let scope = row.scope.trimmingCharacters(in: .whitespaces)
            let roleName = row.roleName.trimmingCharacters(in: .whitespaces)
            guard !scope.isEmpty, !roleName.isEmpty else { continue }
            manual.append(ManualRole(tenantKey: tenantKey, scope: .azureResource(scope: scope, roleDefinitionId: roleName), displayName: roleName))
        }
        for row in groups where !row.groupId.trimmingCharacters(in: .whitespaces).isEmpty {
            manual.append(ManualRole(tenantKey: tenantKey, scope: .group(groupId: row.groupId.trimmingCharacters(in: .whitespaces), accessId: row.access),
                                     displayName: row.displayName.isEmpty ? row.groupId : row.displayName))
        }
        model.setManualRoles(manual, for: tenantKey)
        dismiss()
    }
}

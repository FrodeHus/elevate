import SwiftUI
import ElevateCore

/// A manual-roles tenant's Known roles, as a page over its roles in the panel: the three
/// categories, one scrolling list, Cancel and Save below. The draft is the model's.
struct ConfigureRolesView: View {
    @Environment(AppModel.self) private var model
    let tenantKey: TenantKey

    @State private var catalogue: [CatalogueRole] = []
    @State private var catalogueError: String?

    static let azureRoleNames = ["Owner", "Contributor", "Reader", "User Access Administrator", "Key Vault Administrator", "Storage Blob Data Contributor"]

    var body: some View {
        @Bindable var model = model
        VStack(spacing: 0) {
            if let draft = Binding($model.knownRolesDraft) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        Text("Roles you believe you are eligible for. They are unverified until Entra confirms them: activation is still validated there.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        Picker("Category", selection: draft.category) {
                            ForEach(KnownRolesDraft.Category.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                        }
                        .pickerStyle(.segmented).labelsHidden()
                        switch draft.wrappedValue.category {
                        case .entra: entra(draft)
                        case .azure: azure(draft)
                        case .groups: groups(draft)
                        }
                    }
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                Divider()
                RunFooterBar(text: "\(Plural.count(draft.wrappedValue.count, "role")) listed") {
                    // Escape already steps back through the panel; a second handler would fight it.
                    Button("Cancel") { model.closeKnownRoles() }.controlSize(.large)
                    Button("Save") { model.saveKnownRoles(catalogue: catalogue) }
                        .buttonStyle(.borderedProminent).controlSize(.large)
                }
            }
        }
        .onAppear(perform: loadCatalogue)
    }

    // MARK: Entra

    @ViewBuilder private func entra(_ draft: Binding<KnownRolesDraft>) -> some View {
        TextField("Search roles", text: draft.search).textFieldStyle(.roundedBorder)
        if let catalogueError {
            Text(catalogueError).font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
        }
        let query = draft.wrappedValue.search
        let shown = query.isEmpty ? catalogue : catalogue.filter { $0.displayName.localizedCaseInsensitiveContains(query) }
        LazyVStack(alignment: .leading, spacing: 8) {
            ForEach(shown) { role in
                Toggle(isOn: Binding(get: { draft.wrappedValue.entra.contains(role.templateId) },
                                     set: { on in if on { draft.wrappedValue.entra.insert(role.templateId) } else { draft.wrappedValue.entra.remove(role.templateId) } })) {
                    VStack(alignment: .leading, spacing: 2) {
                        HStack { Text(role.displayName); if role.isPrivileged { StatusPill(text: "privileged", help: "Microsoft classes this role as privileged") } }
                        Text(role.description).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                    }
                }
                .toggleStyle(.checkbox)
            }
            if shown.isEmpty && !catalogue.isEmpty {
                Text("No role matches “\(query)”.").font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    // MARK: Azure

    @ViewBuilder private func azure(_ draft: Binding<KnownRolesDraft>) -> some View {
        Text("Scope is the full resource ID, for example /subscriptions/<id> or /subscriptions/<id>/resourceGroups/<name>.")
            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        ForEach(draft.azure) { $row in
            // Stacked: a resource ID is too long to share a line with the role.
            VStack(alignment: .leading, spacing: 6) {
                TextField("Scope", text: $row.scope).textFieldStyle(.roundedBorder)
                HStack {
                    TextField("Role name", text: $row.roleName).textFieldStyle(.roundedBorder)
                    Menu {
                        ForEach(Self.azureRoleNames, id: \.self) { name in Button(name) { row.roleName = name } }
                    } label: { Image(systemName: "chevron.down") }
                        .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                        .accessibilityLabel("Suggested roles")
                    Button { draft.wrappedValue.azure.removeAll { $0.id == row.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless).accessibilityLabel("Remove row")
                }
            }
            .padding(10)
            .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 6))
        }
        Button("Add row") { draft.wrappedValue.azure.append(.init()) }
    }

    // MARK: Groups

    @ViewBuilder private func groups(_ draft: Binding<KnownRolesDraft>) -> some View {
        Text("The group ID is the group's object ID in Entra ID.").font(.caption).foregroundStyle(.secondary)
        ForEach(draft.groups) { $row in
            VStack(alignment: .leading, spacing: 6) {
                TextField("Group ID", text: $row.groupId).textFieldStyle(.roundedBorder)
                HStack {
                    TextField("Display name", text: $row.displayName).textFieldStyle(.roundedBorder)
                    Picker("Access", selection: $row.access) { Text("Member").tag(GroupAccess.member); Text("Owner").tag(GroupAccess.owner) }
                        .labelsHidden().fixedSize()
                    Button { draft.wrappedValue.groups.removeAll { $0.id == row.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless).accessibilityLabel("Remove row")
                }
            }
            .padding(10)
            .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 6))
        }
        Button("Add row") { draft.wrappedValue.groups.append(.init()) }
    }

    private func loadCatalogue() {
        do {
            catalogue = try RoleCatalogue.entraBuiltInRoles()
        } catch {
            catalogue = []
            catalogueError = "Could not load the built-in role catalogue: \(error.localizedDescription)"
        }
    }
}

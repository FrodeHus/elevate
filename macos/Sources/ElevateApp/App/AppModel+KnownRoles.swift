import Foundation
import ElevateCore

/// The roles a manual-roles tenant is believed to be eligible for, as edited on its Known roles
/// page. Held by the model so a panel that closes and reopens keeps what was typed.
struct KnownRolesDraft: Equatable {
    enum Category: String, CaseIterable { case entra = "Entra roles", azure = "Azure resources", groups = "Groups" }
    struct AzureRow: Identifiable, Equatable { let id = UUID(); var scope = ""; var roleName = "Contributor" }
    struct GroupRow: Identifiable, Equatable { let id = UUID(); var groupId = ""; var displayName = ""; var access: GroupAccess = .member }

    let tenantKey: TenantKey
    var category = Category.entra
    var search = ""
    var entra: Set<String> = []          // template ids
    var azure: [AzureRow] = []
    var groups: [GroupRow] = []

    /// The rows that would be saved: blank Azure and group rows are left out.
    var count: Int {
        entra.count
            + azure.count { !$0.scope.trimmed.isEmpty && !$0.roleName.trimmed.isEmpty }
            + groups.count { !$0.groupId.trimmed.isEmpty }
    }
}

private extension String {
    var trimmed: String { trimmingCharacters(in: .whitespaces) }
}

@MainActor
extension AppModel {
    /// Opens the tenant's Known roles page, with a draft read from what is saved.
    func openKnownRoles(_ key: TenantKey) {
        select(.tenant(key))
        var draft = KnownRolesDraft(tenantKey: key)
        for m in manualRoles(for: key) {
            switch m.scope {
            case .entraDirectory(let id, _): draft.entra.insert(id)
            case .azureResource(let scope, let roleDefinitionId): draft.azure.append(.init(scope: scope, roleName: roleDefinitionId))
            case .group(let gid, let access): draft.groups.append(.init(groupId: gid, displayName: m.displayName, access: access))
            case .appRole: break   // app roles are discovered, never configured by hand
            }
        }
        knownRolesDraft = draft
    }

    /// Back to the tenant; the draft goes with it.
    func closeKnownRoles() { knownRolesDraft = nil }

    /// Saves the draft as the tenant's manual roles and returns to the tenant.
    func saveKnownRoles(catalogue: [CatalogueRole]) {
        guard let draft = knownRolesDraft else { return }
        let key = draft.tenantKey
        let existingEntra = manualRoles(for: key).reduce(into: [String: String]()) { names, role in
            if case .entraDirectory(let id, _) = role.scope { names[id] = role.displayName }
        }
        var manual: [ManualRole] = draft.entra.sorted().map { templateId in
            let name = catalogue.first { $0.templateId == templateId }?.displayName ?? existingEntra[templateId] ?? templateId
            return ManualRole(tenantKey: key, scope: .entraDirectory(roleDefinitionId: templateId, directoryScopeId: "/"), displayName: name)
        }
        for row in draft.azure {
            let scope = row.scope.trimmed, roleName = row.roleName.trimmed
            guard !scope.isEmpty, !roleName.isEmpty else { continue }
            manual.append(ManualRole(tenantKey: key, scope: .azureResource(scope: scope, roleDefinitionId: roleName), displayName: roleName))
        }
        for row in draft.groups where !row.groupId.trimmed.isEmpty {
            manual.append(ManualRole(tenantKey: key, scope: .group(groupId: row.groupId.trimmed, accessId: row.access),
                                     displayName: row.displayName.isEmpty ? row.groupId.trimmed : row.displayName))
        }
        setManualRoles(manual, for: key)
        knownRolesDraft = nil
    }
}

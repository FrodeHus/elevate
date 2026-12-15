using Elevate.Core.Catalogue;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>The categories of the Known roles page.</summary>
public enum KnownRolesCategory
{
    Entra,
    Azure,
    Groups,
}

/// <summary>
/// The roles a manual-roles tenant is believed to be eligible for, as edited on its Known roles
/// page. Held by the model so a flyout that closes and reopens keeps what was typed. Port of the
/// macOS <c>KnownRolesDraft</c>.
/// </summary>
public sealed class KnownRolesDraft(TenantKey tenantKey)
{
    public sealed class AzureRow
    {
        public string Scope { get; set; } = string.Empty;

        public string RoleName { get; set; } = "Contributor";
    }

    public sealed class GroupRow
    {
        public string GroupId { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public GroupAccess Access { get; set; } = GroupAccess.Member;
    }

    public TenantKey TenantKey { get; } = tenantKey;

    public KnownRolesCategory Category { get; set; }

    public string Search { get; set; } = string.Empty;

    /// <summary>Template ids of the checked Entra roles.</summary>
    public HashSet<string> Entra { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<AzureRow> Azure { get; } = [];

    public List<GroupRow> Groups { get; } = [];

    /// <summary>The rows that would be saved: blank Azure and group rows are left out.</summary>
    public int Count => Entra.Count
        + Azure.Count(r => r.Scope.Trim().Length > 0 && r.RoleName.Trim().Length > 0)
        + Groups.Count(r => r.GroupId.Trim().Length > 0);
}

/// <summary>The Known roles page. Port of <c>AppModel+KnownRoles.swift</c>.</summary>
public sealed partial class AppModel
{
    /// <summary>The Known roles page and what is typed on it, over the tenant's roles.</summary>
    public KnownRolesDraft? KnownRolesDraft { get; private set; }

    /// <summary>Opens the tenant's Known roles page, with a draft read from what is saved.</summary>
    public void OpenKnownRoles(TenantKey key)
    {
        Select(new PanelSelection.Tenant(key));
        var draft = new KnownRolesDraft(key);
        foreach (var manual in ManualRoles(key))
        {
            switch (manual.Scope)
            {
                case EntraDirectoryScope entra:
                    draft.Entra.Add(entra.RoleDefinitionId);
                    break;
                case AzureResourceScope azure:
                    draft.Azure.Add(new KnownRolesDraft.AzureRow { Scope = azure.Scope, RoleName = azure.RoleDefinitionId });
                    break;
                case GroupScope group:
                    draft.Groups.Add(new KnownRolesDraft.GroupRow { GroupId = group.GroupId, DisplayName = manual.DisplayName, Access = group.AccessId });
                    break;
                default:
                    break;   // app roles are discovered, never configured by hand
            }
        }

        KnownRolesDraft = draft;
        Touch();
    }

    /// <summary>Back to the tenant; the draft goes with it.</summary>
    public void CloseKnownRoles()
    {
        KnownRolesDraft = null;
        Touch();
    }

    /// <summary>Saves the draft as the tenant's manual roles and returns to the tenant.</summary>
    /// <param name="catalogueNames">Display names of the built-in Entra roles by template id.</param>
    public void SaveKnownRoles(IReadOnlyDictionary<string, string> catalogueNames)
    {
        ArgumentNullException.ThrowIfNull(catalogueNames);
        if (KnownRolesDraft is not { } draft)
        {
            return;
        }

        var key = draft.TenantKey;
        var existing = ManualRoles(key)
            .Where(m => m.Scope is EntraDirectoryScope)
            .ToDictionary(m => ((EntraDirectoryScope)m.Scope).RoleDefinitionId, m => m.DisplayName, StringComparer.OrdinalIgnoreCase);
        var manual = draft.Entra.Order(StringComparer.Ordinal).Select(id =>
            new ManualRole(key, new EntraDirectoryScope(id, "/"), catalogueNames.GetValueOrDefault(id) ?? existing.GetValueOrDefault(id) ?? id)).ToList();
        foreach (var row in draft.Azure)
        {
            var scope = row.Scope.Trim();
            var roleName = row.RoleName.Trim();
            if (scope.Length > 0 && roleName.Length > 0)
            {
                manual.Add(new ManualRole(key, new AzureResourceScope(scope, roleName), roleName));
            }
        }

        foreach (var row in draft.Groups)
        {
            var groupId = row.GroupId.Trim();
            if (groupId.Length > 0)
            {
                var name = row.DisplayName.Trim();
                manual.Add(new ManualRole(key, new GroupScope(groupId, row.Access), name.Length == 0 ? groupId : name));
            }
        }

        SetManualRoles(manual, key);
        KnownRolesDraft = null;
        Touch();
    }
}

using Elevate.Core.Models;

namespace Elevate.Core.Support;

/// <summary>
/// The second line of a role row: scope name, scope type and how the assignment is held —
/// "Production · Subscription · via Ops". Only what is known is said: a missing source is left
/// out, never shown as direct.
/// </summary>
public static class RoleCaption
{
    /// <param name="parent">The subscription's name for a scope beneath one; null while a heading above the row already names it.</param>
    public static string Text(EligibleRole role, ActiveAssignment? assignment = null, string? parent = null)
    {
        ArgumentNullException.ThrowIfNull(role);
        List<string> parts = [];
        switch (role.Key.Scope)
        {
            case EntraDirectoryScope e:
                parts = ["Entra ID", e.DirectoryScopeId == "/" ? "Tenant-wide" : $"Scoped to {e.DirectoryScopeId}"];
                break;
            case AzureResourceScope a:
                var segments = ArmScope.Segments(a.Scope);
                var last = segments.Count > 0 ? segments[^1] : null;
                var name = ArmScope.DisplayName(role.Detail ?? assignment?.ScopeCaption) ?? last?.Name ?? a.Scope;
                var under = last?.Kind is ArmScopeKind.Subscription or ArmScopeKind.ManagementGroup ? null : parent;
                var label = ArmScope.Label(last?.Kind ?? ArmScopeKind.Unknown);
                parts = [under is null ? name : $"{under} / {name}", char.ToUpperInvariant(label[0]) + label[1..]];
                break;
            case GroupScope g:
                parts = [g.AccessId == GroupAccess.Owner ? "Group ownership" : "Group membership"];
                break;
            case AppRoleScope:
                parts = [(role.Detail ?? assignment?.ScopeCaption) is { } app ? $"Application · {app}" : "Application"];
                break;
        }

        if (Source(role, assignment) is { } source)
        {
            parts.Add(source);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// An assignment speaks for itself; an eligibility says how it is granted. A hand-listed role
    /// has no provenance to report.
    /// </summary>
    public static string? Source(EligibleRole role, ActiveAssignment? assignment)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (assignment is not null)
        {
            return assignment.Source switch
            {
                null => null,
                { IsGroup: false } => "Direct",
                { GroupName: { } group } => $"via {group}",
                _ => "via group",
            };
        }

        if (role.Source == RoleSource.Manual)
        {
            return "manual";
        }

        return role.ViaGroup is not { } via ? "Direct" : via == "group" ? "via group" : $"via {via}";
    }
}

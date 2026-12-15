using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>What the panel is pointed at: every tenant, one tenant, or one profile opened from Home.</summary>
public abstract record PanelSelection
{
    public sealed record AllTenants : PanelSelection;

    public sealed record Tenant(TenantKey Key) : PanelSelection;

    public sealed record Profile(Guid Id) : PanelSelection;

    public sealed record Settings : PanelSelection;
}

/// <summary>What the panel's main view shows for the current <see cref="PanelSelection"/> and browsing state.</summary>
public abstract record PanelContent
{
    public sealed record Home : PanelContent;

    public sealed record RoleList : PanelContent;

    /// <summary>Every checked role, grouped by account and tenant, before saving or activating.</summary>
    public sealed record ReviewSelection : PanelContent;

    public sealed record Tenant(TenantKey Key) : PanelContent;

    public sealed record Profile(Guid Id) : PanelContent;

    public sealed record AccessPackages(TenantKey Key) : PanelContent;

    public sealed record RequestPackage(TenantKey Key, AccessPackage Package) : PanelContent;

    /// <summary>One incoming request in full, then the decision on it, over To review.</summary>
    public sealed record ReviewRequest(ApprovalKey Key) : PanelContent;

    /// <summary>Ending roles a run of this profile activated, over the profile's run form.</summary>
    public sealed record DeactivateProfile(Guid Id) : PanelContent;

    /// <summary>The roles a manual-roles tenant is believed to hold, over the tenant's roles.</summary>
    public sealed record KnownRoles(TenantKey Key) : PanelContent;

    /// <summary>The profile library, a profile's editor, or a new profile, over the view they were opened from.</summary>
    public sealed record Profiles(ProfilesPage Page) : PanelContent;

    public sealed record Settings : PanelContent;
}

/// <summary>The tabs of the access packages view.</summary>
public enum AccessPackageTab
{
    Available,
    Requested,
    Assigned,
    Declined,
}

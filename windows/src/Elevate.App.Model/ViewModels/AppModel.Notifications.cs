using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>Notification privacy and what a click on a role toast may open. Port of macOS AppModel+Notifications.</summary>
public sealed partial class AppModel
{
    /// <summary>
    /// Turns private previews on or off and rebuilds every scheduled toast, role and package alike,
    /// so content already waiting in the schedule follows the new choice even when its time is unchanged.
    /// </summary>
    public async Task SetHideNotificationDetailsAsync(bool hide)
    {
        Settings.HideNotificationDetails = hide;
        Notifier.SetHidesDetails(hide);
        await RescheduleNotificationsAsync();
        await ReschedulePackageExpiriesAsync();
    }

    /// <summary>An "expires in 5 minutes" click that came before its tenant was read this session.</summary>
    public (RoleKey Key, DateTimeOffset? ExpectedEnd, string? Instance)? PendingRoleAlert { get; private set; }

    /// <summary>
    /// A click on a role toast. An "expires in 5 minutes" toast (<paramref name="expectedEnd"/> set)
    /// is checked against the assignment it announced (<paramref name="instance"/>; the role as a
    /// whole for an older toast without one): if that assignment ended, the toast is out of date and
    /// the panel says so instead of opening a form for a same-named role. Before the tenant has been
    /// read this session nothing is known to have ended, so the alert waits for that read. Returns
    /// true when the activation form will open, false when the panel should be shown instead.
    /// </summary>
    public bool OpenRoleAlert(RoleKey key, DateTimeOffset? expectedEnd, string? instance = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (expectedEnd is not null && !RolesReadAt.ContainsKey(key.TenantKey))
        {
            PendingRoleAlert = (key, expectedEnd, instance);
            return false;
        }

        var tenant = Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
        var current = instance is null ? Assignment(key) : Active.Instances(key).FirstOrDefault(a => ExpiryAlert.Identity(a) == instance);
        if (expectedEnd is not null && ExpiryAlert.IsOutdated(current, DateTimeOffset.UtcNow))
        {
            Notice = $"{SummaryName(key)} in {tenant} has already ended; that alert is out of date. Activate it again from the role list if you still need it.";
            return false;
        }

        if (Role(key) is null)
        {
            // A role that is not listed (its tenant has not been read yet) has no form to show.
            Notice = $"{SummaryName(key)} is not loaded yet. Open it from the role list once the tenant has refreshed.";
            return false;
        }

        PendingExtend = key;
        return true;
    }

    /// <summary>The tenant's read this session landed: answer an alert that was waiting for it.</summary>
    internal void ResolvePendingRoleAlert(TenantKey tenant)
    {
        if (PendingRoleAlert is not { } alert || alert.Key.TenantKey != tenant || !RolesReadAt.ContainsKey(tenant))
        {
            return;
        }

        PendingRoleAlert = null;
        OpenRoleAlert(alert.Key, alert.ExpectedEnd, alert.Instance);
    }
}

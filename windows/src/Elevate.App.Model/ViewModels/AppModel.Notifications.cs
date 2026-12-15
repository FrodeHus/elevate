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

    /// <summary>
    /// A click on a role toast. An "expires in 5 minutes" toast (<paramref name="expectedEnd"/> set)
    /// is checked against the live assignment first: if that assignment ended, the toast is out of
    /// date and the panel says so instead of opening a form for a same-named role. Returns true when
    /// the activation form will open, false when the panel should show the notice instead.
    /// </summary>
    public bool OpenRoleAlert(RoleKey key, DateTimeOffset? expectedEnd)
    {
        ArgumentNullException.ThrowIfNull(key);
        var tenant = Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
        if (expectedEnd is not null && ExpiryAlert.IsOutdated(Assignment(key), DateTimeOffset.UtcNow))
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
}

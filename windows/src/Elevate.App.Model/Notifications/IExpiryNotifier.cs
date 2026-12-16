using Elevate.Core.Models;

namespace Elevate.App.Notifications;

/// <summary>One delivered access package assignment with an end date, for the timed "expired" toast.</summary>
public sealed record PackageExpiry(string Id, string PackageName, string TenantName, DateTimeOffset At);

/// <summary>Port of the macOS <c>ExpiryNotifying</c> protocol: expiry toasts and one-off notices.</summary>
public interface IExpiryNotifier
{
    /// <summary>Replaces every scheduled expiry notification with one per active assignment.</summary>
    Task RescheduleAsync(
        IReadOnlyList<ActiveAssignment> assignments,
        IReadOnlyDictionary<RoleKey, string> names,
        IReadOnlyDictionary<TenantKey, string> tenantNames);

    /// <summary>Replaces every scheduled access package expiry notification with one per delivered assignment.</summary>
    Task SetPackageExpiriesAsync(IReadOnlyList<PackageExpiry> expiries);

    /// <summary>Posts a notification immediately.</summary>
    Task NotifyAsync(string title, string body);

    /// <summary>A new request to review; clicking it opens To review at <paramref name="request"/>.</summary>
    Task NotifyApprovalAsync(string title, string body, ApprovalKey request) => NotifyAsync(title, body);

    /// <summary>
    /// Reset Elevate: cancels every scheduled and in-process expiry toast and removes Elevate's
    /// delivered ones from Action Center. Throws when that cannot be confirmed. Leaves the
    /// Windows notification permission alone.
    /// </summary>
    Task ClearAllAsync() => Task.WhenAll(
        RescheduleAsync([], new Dictionary<RoleKey, string>(), new Dictionary<TenantKey, string>()),
        SetPackageExpiriesAsync([]));

    /// <summary>Private previews: generic text and no quick actions in every toast from now on.</summary>
    void SetHidesDetails(bool hide)
    {
    }
}

public sealed class NoopNotifier : IExpiryNotifier
{
    public Task RescheduleAsync(
        IReadOnlyList<ActiveAssignment> assignments,
        IReadOnlyDictionary<RoleKey, string> names,
        IReadOnlyDictionary<TenantKey, string> tenantNames) => Task.CompletedTask;

    public Task SetPackageExpiriesAsync(IReadOnlyList<PackageExpiry> expiries) => Task.CompletedTask;

    public Task NotifyAsync(string title, string body) => Task.CompletedTask;
}

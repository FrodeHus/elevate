using Elevate.Core.Auth;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.Cli.Session;

/// <summary>Pending approvals and decisions. Port of <c>AppModel.Approvals</c>.</summary>
public sealed partial class ElevateSession
{
    public const string NoLongerPending = "This request is no longer pending.";

    public const string RequestChanged = "This request changed since it was read, so nothing was sent. Review it again.";

    /// <summary>
    /// Every pending request, oldest first (a missing time first), then tenant name, tenant id,
    /// identity, kind and id, so the order is the same on every run.
    /// </summary>
    public IReadOnlyList<ApprovalRequest> ApprovalsOrdered =>
        [.. AllApprovals
            .OrderBy(r => r.CreatedAt ?? DateTimeOffset.MinValue)
            .ThenBy(r => TenantName(r.TenantKey), StringComparer.Ordinal)
            .ThenBy(r => r.TenantKey.TenantId, StringComparer.Ordinal)
            .ThenBy(r => r.TenantKey.IdentityId, StringComparer.Ordinal)
            .ThenBy(r => r.Kind.ToString(), StringComparer.Ordinal)
            .ThenBy(r => r.Id, StringComparer.Ordinal)];

    /// <summary>The subscription's name when a role in that tenant sits on it; never guessed from a caption elsewhere.</summary>
    public string? SubscriptionName(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ArmScope.Segments(request.ScopePath).FirstOrDefault(s => s.Kind == ArmScopeKind.Subscription)?.Scope is not { } subscription)
        {
            return null;
        }

        return Roles.GetValueOrDefault(request.TenantKey)?
            .Where(r => r.Key.Scope is AzureResourceScope a && string.Equals(a.Scope, subscription, StringComparison.OrdinalIgnoreCase))
            .Select(r => ArmScope.DisplayName(r.Detail))
            .FirstOrDefault(n => n is not null);
    }

    public string ScopeText(ApprovalRequest request) => request.ScopeText(SubscriptionName(request));

    /// <summary>The supported portal for this kind, opened in the request's tenant.</summary>
    public static AdminPortal PortalFor(ApprovalRequest request) =>
        request.Kind == RoleScopeKind.AzureResource ? AdminPortal.Azure : AdminPortal.Entra;

    public static string PortalMessage(ApprovalRequest request)
    {
        var portal = PortalFor(request);
        return $"{request.PortalReason ?? "This request cannot be decided from Elevate."} {portal.Title}: {portal.Uri(request.TenantKey.TenantId)}";
    }

    /// <summary>
    /// Sends one Approve or Deny for the request exactly as it was read. The provider's list is read
    /// again first, so nothing goes out on a changed or settled request. False when it is no longer
    /// pending; throws with the reason when nothing was sent or the service refused.
    /// </summary>
    public async Task<bool> DecideAsync(ApprovalRequest reviewed, bool approve, string? justification, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reviewed);
        var reason = (justification ?? string.Empty).Trim();
        var identity = Identity(reviewed.TenantKey.IdentityId);
        var tenant = Tenant(reviewed.TenantKey);
        if (identity is null || tenant is null)
        {
            throw new PimException(PimErrorKind.Unexpected, "That account is no longer signed in.");
        }

        if (!reviewed.CanDecide || !ApprovalProviders.TryGetValue(reviewed.Kind, out var provider))
        {
            throw new PimException(PimErrorKind.Unexpected, PortalMessage(reviewed));
        }

        if (!approve && reason.Length == 0)
        {
            throw new PimException(PimErrorKind.Unexpected, "A denial needs a reason.");
        }

        IReadOnlyList<ApprovalRequest> live;
        try
        {
            live = await InteractionRetry.RunAsync(Tokens, identity, tenant.TenantId, provider.Scopes,
                () => provider.PendingApprovalsAsync(identity, tenant, ct), ct: ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new PimException(PimErrorKind.Unexpected, $"Nothing was sent, because the request could not be checked first: {Describe(e)}");
        }

        StoreApprovals(reviewed.TenantKey, reviewed.Kind, live);
        var current = live.FirstOrDefault(r => r.Key == reviewed.Key);
        if (current is null)
        {
            return false;
        }

        if (current != reviewed)
        {
            throw new PimException(PimErrorKind.Unexpected, RequestChanged);
        }

        try
        {
            await InteractionRetry.RunAsync(Tokens, identity, tenant.TenantId, provider.Scopes, async () =>
            {
                await provider.DecideAsync(current, approve, reason, identity, ct).ConfigureAwait(false);
                return true;
            }, ct: ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The service may have taken it before the answer was lost, or someone else was first: look before inviting another try.
            var message = Describe(e).TrimEnd('.');
            try
            {
                live = await provider.PendingApprovalsAsync(identity, tenant, ct).ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                throw new PimException(PimErrorKind.Unexpected, $"{message}. Elevate could not check whether the decision arrived; refresh before you try again.");
            }

            StoreApprovals(reviewed.TenantKey, reviewed.Kind, live);
            return live.Any(r => r.Key == reviewed.Key)
                ? throw new PimException(PimErrorKind.Unexpected, $"{message}. The request is still pending.")
                : false;
        }

        lock (_sync)
        {
            if (Approvals.TryGetValue(reviewed.TenantKey, out var byKind) && byKind.TryGetValue(reviewed.Kind, out var list))
            {
                list.RemoveAll(r => r.Key == reviewed.Key);
            }
        }

        return true;
    }

    private void StoreApprovals(TenantKey key, RoleScopeKind kind, IReadOnlyList<ApprovalRequest> list)
    {
        lock (_sync)
        {
            if (!Approvals.TryGetValue(key, out var byKind))
            {
                byKind = [];
                Approvals[key] = byKind;
            }

            byKind[kind] = [.. list];
        }
    }
}

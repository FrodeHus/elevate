using Elevate.Core.Auth;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Providers;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>How one attempt to send a decision ended.</summary>
public enum DecisionOutcome
{
    /// <summary>The service took the decision. Not a grant: a further stage may still be waiting.</summary>
    Submitted,

    /// <summary>Someone else settled it first, or it was withdrawn.</summary>
    NoLongerPending,

    /// <summary>The request reads differently from what the reviewer saw. Nothing was sent.</summary>
    Changed,

    /// <summary>Nothing was sent, or the service refused; <see cref="AppModel.ApprovalErrors"/> says which.</summary>
    Failed,
}

/// <summary>Pending approvals and decisions. Port of <c>AppModel+Approvals.swift</c>.</summary>
public sealed partial class AppModel
{
    public const string RequestChanged = "This request changed since you opened it, so nothing was sent. Check the details and decide again.";
    public const string NoLongerPending = "This request is no longer pending.";

    /// <summary>
    /// Requests awaiting this user's decision, per tenant and kind. Session only: approvals are
    /// read on every refresh and a failed read keeps the previous list, marked as such.
    /// </summary>
    public Dictionary<TenantKey, Dictionary<RoleScopeKind, List<ApprovalRequest>>> Approvals { get; } = [];

    /// <summary>Requests whose decision is being sent, from any window.</summary>
    public HashSet<ApprovalKey> DecisionInFlight { get; } = [];

    /// <summary>Last decision failure per request, shown on the row and in the window.</summary>
    public Dictionary<ApprovalKey, string> ApprovalErrors { get; } = [];

    /// <summary>Approval readers/deciders, one per kind, rebuilt with the coordinator when the client id changes.</summary>
    internal Dictionary<RoleScopeKind, IApprovalProvider> ApprovalProviders { get; private set; } = [];

    private static Dictionary<RoleScopeKind, IApprovalProvider> MakeApprovalProviders(IHttpClient http, ITokenProvider tokens) => new()
    {
        [RoleScopeKind.EntraDirectory] = new EntraApprovalProvider(http, tokens),
        [RoleScopeKind.Group] = new GroupApprovalProvider(http, tokens),
        [RoleScopeKind.AppRole] = new AppRoleApprovalProvider(http, tokens),
        [RoleScopeKind.AzureResource] = new AzureApprovalProvider(http, tokens),
    };

    // MARK: Derived

    public IEnumerable<ApprovalRequest> AllApprovals => Approvals.Values.SelectMany(byKind => byKind.Values).SelectMany(list => list);

    /// <summary>
    /// Every pending request across accounts and tenants, oldest first, with tiebreaks down to the
    /// request's own key so the order is stable between refreshes. Filtered by the panel search when active.
    /// </summary>
    public IReadOnlyList<ApprovalRequest> ApprovalsOrdered
    {
        get
        {
            var ordered = AllApprovals
                .OrderBy(r => r.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenBy(ApprovalTenantName, StringComparer.Ordinal)
                .ThenBy(r => r.TenantKey.TenantId, StringComparer.Ordinal)
                .ThenBy(r => r.TenantKey.IdentityId, StringComparer.Ordinal)
                .ThenBy(r => r.Kind)
                .ThenBy(r => r.Id, StringComparer.Ordinal);
            if (!IsFiltering)
            {
                return [.. ordered];
            }

            return [.. ordered.Where(r => new[]
            {
                r.RequesterName, r.TargetName, ApprovalScopeText(r), r.ScopePath ?? string.Empty, ApprovalTenantName(r),
                Identity(r.TenantKey.IdentityId)?.Upn ?? r.TenantKey.IdentityId,
            }.Any(text => PanelFilter.Matches(SearchQuery, text)))];
        }
    }

    /// <summary>The panel's approvals, narrowed to one account and tenant; null is every one.</summary>
    public IReadOnlyList<ApprovalRequest> ApprovalsIn(TenantKey? tenant) =>
        tenant is { } key ? [.. ApprovalsOrdered.Where(r => r.TenantKey == key)] : ApprovalsOrdered;

    /// <summary>The tray badge's condition: everything pending, never narrowed by a search or a scope.</summary>
    public int PendingApprovalCount => AllApprovals.Count();

    /// <summary>One request in the unfiltered set, so a window showing it is never emptied by the panel search.</summary>
    public ApprovalRequest? Approval(ApprovalKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Approvals.GetValueOrDefault(key.TenantKey)?.GetValueOrDefault(key.Kind)?.FirstOrDefault(r => r.Key == key);
    }

    public string ApprovalTenantName(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Tenant(request.TenantKey)?.DisplayName ?? request.TenantKey.TenantId;
    }

    /// <summary>Kind, scope and type, with the subscription by name only when a role in that tenant told us one.</summary>
    public string ApprovalScopeText(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.SubscriptionId is { } id
            ? Subscriptions(request.TenantKey).FirstOrDefault(s => string.Equals(s.SubscriptionId, id, StringComparison.OrdinalIgnoreCase))?.Name
            : null;
        return request.ScopeText(name);
    }

    /// <summary>Two requests that would read the same: their exact paths tell them apart.</summary>
    public bool HasTwin(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var text = ApprovalScopeText(request);
        return AllApprovals.Any(r => r.Key != request.Key && r.TargetName == request.TargetName && ApprovalScopeText(r) == text);
    }

    // MARK: Announcements

    /// <summary>
    /// Notifies once per request the user has not seen before. Only adds here: a single tenant's
    /// refresh knows nothing about the tenants not yet read, so <see cref="RefreshAllAsync"/> prunes instead.
    /// </summary>
    internal async Task AnnounceNewApprovalsAsync()
    {
        var all = AllApprovals.ToList();
        var fresh = ApprovalDiff.NewRequests(Settings.SeenApprovals, Settings.SeenApprovalIds, all);
        // Marked before the first await, so a concurrently refreshing tenant cannot announce them again.
        var seen = new HashSet<ApprovalKey>(Settings.SeenApprovals);
        seen.UnionWith(all.Select(r => r.Key));
        Settings.SeenApprovals = seen;
        foreach (var r in fresh)
        {
            try
            {
                var account = Identity(r.TenantKey.IdentityId) is { } identity ? $" · {identity.Upn}" : string.Empty;
                await Notifier.NotifyApprovalAsync("Approval requested", $"{r.TargetName} for {r.RequesterName}, {ApprovalTenantName(r)}{account}", r.Key);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogError($"Notifications: {e.Message}");
            }
        }
    }

    /// <summary>
    /// After a full sweep the seen set is cut back to what is still pending, so a request that is
    /// withdrawn and comes back notifies again. Only lists that were read count: forgetting the
    /// requests of one that failed would announce them twice.
    /// </summary>
    internal void PruneSeenApprovals()
    {
        var current = AllApprovals.Select(r => r.Key).ToHashSet();
        Settings.SeenApprovals = Settings.SeenApprovals.Where(key =>
            current.Contains(key)
            || (Tenant(key.TenantKey) is not null && Sources.GetValueOrDefault(SourceOf(key)) is not { Problem: null })).ToHashSet();
        if (Settings.SeenApprovalIds.Count == 0)
        {
            return;
        }

        // The bare ids of older versions go once every list has been read: nothing can be announced twice after that.
        var everythingRead = State.Tenants.All(t =>
        {
            var read = Sources.Where(s => s.Key.Tenant == t.Key && s.Key.List == AccessList.Review).ToList();
            return read.Count > 0 && read.All(s => s.Value.Problem is null || s.Value.Problem.Kind == AccessProblemKind.NotPermitted);
        });
        if (everythingRead)
        {
            Settings.SeenApprovalIds = new HashSet<string>();
        }
    }

    /// <summary>Forgets the approvals of the matching tenants, with their in-flight, error and freshness state.</summary>
    internal void DropApprovals(Func<TenantKey, bool> matches)
    {
        foreach (var key in Approvals.Keys.Where(matches).ToList())
        {
            Approvals.Remove(key);
        }

        DecisionInFlight.RemoveWhere(k => matches(k.TenantKey));
        RemoveWhere(ApprovalErrors, k => matches(k.TenantKey));
        RemoveWhere(Sources, s => matches(s.Tenant));
        RemoveWhere(ApprovalReads, s => matches(s.Tenant));
    }

    // MARK: Decisions

    /// <summary>
    /// Sends one Approve or Deny for the request exactly as the reviewer saw it. The list it came
    /// from is read again first, so nothing is sent on a stale, changed or settled request.
    /// </summary>
    public async Task<DecisionOutcome> DecideAsync(ApprovalRequest reviewed, bool approve, string justification, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reviewed);
        var key = reviewed.Key;
        var reason = (justification ?? string.Empty).Trim();
        DecisionOutcome Refuse(string message, DecisionOutcome outcome = DecisionOutcome.Failed)
        {
            // A request whose tenant or account went away has no row left to show the message.
            if (Tenant(key.TenantKey) is not null && Identity(key.TenantKey.IdentityId) is not null)
            {
                ApprovalErrors[key] = message;
            }

            LogError($"Approval {reviewed.TargetName}: {message}");
            Touch();
            return outcome;
        }

        if (DecisionInFlight.Contains(key))
        {
            return Refuse("A decision for this request is already being sent.");
        }

        if (Identity(key.TenantKey.IdentityId) is not { } identity || Tenant(key.TenantKey) is not { } tenant)
        {
            return Refuse("That account is no longer signed in.");
        }

        if (!reviewed.CanDecide || !ApprovalProviders.TryGetValue(key.Kind, out var provider))
        {
            return Refuse("This request cannot be decided from Elevate.");
        }

        if (!approve && reason.Length == 0)
        {
            return Refuse("A denial needs a reason.");
        }

        if (!IsOnline)
        {
            return Refuse("Offline. Reconnect to send a decision.");
        }

        var generation = ConfigGeneration;
        var source = SourceOf(key);
        const string interrupted = "Decision not completed; refresh and try again";
        DecisionInFlight.Add(key);
        ApprovalErrors.Remove(key);
        Touch();
        try
        {
            try
            {
                var live = await InteractionRetry.RunAsync(Tokens, identity, key.TenantKey.TenantId, provider.Scopes,
                    () => provider.PendingApprovalsAsync(identity, tenant, ct), ct: ct);
                if (generation != ConfigGeneration || Tenant(key.TenantKey) is null)
                {
                    return Refuse(interrupted);
                }

                StoreApprovals(live, source);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (generation != ConfigGeneration)
                {
                    return Refuse(interrupted);
                }

                MarkFailed(source, e);
                return Refuse($"Nothing was sent, because the request could not be checked first: {Describe(e)}");
            }

            if (Approval(key) is not { } current)
            {
                return Settled(key);
            }

            if (current != reviewed)
            {
                return Refuse(RequestChanged, DecisionOutcome.Changed);
            }

            try
            {
                await InteractionRetry.RunAsync(Tokens, identity, key.TenantKey.TenantId, provider.Scopes, async () =>
                {
                    await provider.DecideAsync(current, approve, reason, identity, ct);
                    return true;
                }, ct: ct);
                if (generation != ConfigGeneration)
                {
                    return Refuse(interrupted);
                }

                // Drop the row now; the follow-up refresh lists it again if a further approval stage remains.
                Approvals.GetValueOrDefault(key.TenantKey)?.GetValueOrDefault(key.Kind)?.RemoveAll(r => r.Key == key);
                ApprovalReads[source] = ApprovalReads.GetValueOrDefault(source) + 1;
                AccessOutcome = approve ? "Approval submitted" : "Denial submitted";
                RefreshWhenIdle(key.TenantKey, key.Kind);
                return DecisionOutcome.Submitted;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (generation != ConfigGeneration)
                {
                    return Refuse(interrupted);
                }

                // The service may have taken it before the answer was lost, or someone else was first:
                // look before inviting another try. Silent: the user has just seen the prompts there are.
                var message = Describe(e);
                try
                {
                    var live = await provider.PendingApprovalsAsync(identity, tenant, ct);
                    if (generation != ConfigGeneration || Tenant(key.TenantKey) is null)
                    {
                        return Refuse(interrupted);
                    }

                    StoreApprovals(live, source);
                    return Approval(key) is null ? Settled(key) : Refuse($"{message}. The request is still pending.");
                }
                catch (Exception again) when (again is not OperationCanceledException)
                {
                    MarkFailed(source, again);
                    return Refuse($"{message}. Elevate could not check whether the decision arrived; refresh before you try again.");
                }
            }
        }
        finally
        {
            DecisionInFlight.Remove(key);
            Touch();
        }
    }

    private DecisionOutcome Settled(ApprovalKey key)
    {
        ApprovalErrors.Remove(key);
        AccessOutcome = NoLongerPending;
        RefreshWhenIdle(key.TenantKey, key.Kind);
        return DecisionOutcome.NoLongerPending;
    }

    // MARK: Review

    /// <summary>Opens To review on this account and tenant, or on all of them.</summary>
    public void OpenReview(TenantKey? tenant = null)
    {
        OpenActiveOverview();
        AccessScope = tenant;
        AccessView = AccessView.Review;
    }

    /// <summary>A notification was clicked: To review on the request's account and tenant, at the request.</summary>
    public void OpenReview(ApprovalKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        OpenReview(key.TenantKey);
        LastReviewed = key;
        _keepsAccessView = !PanelIsOpen;
    }

    /// <summary>The request open on its review page over To review; the list underneath keeps its place.</summary>
    public ApprovalKey? ReviewingRequest { get; private set; }

    /// <summary>Approve… or Deny… pressed on that page: true approves, false denies, null is the request's details.</summary>
    public bool? RequestDecision { get; set; }

    /// <summary>The decision being written, held here so closing and reopening the flyout keeps it.</summary>
    public RequestDraft RequestDraft { get; private set; } = new();

    /// <summary>Opens a request's review page over To review.</summary>
    public void OpenRequestReview(ApprovalKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        ClearRequestReview();
        ReviewingRequest = key;
        ReviewOpened(key);
    }

    /// <summary>Back to To review, at the request that was open. The draft goes with it.</summary>
    public void CloseRequestReview()
    {
        ClearRequestReview();
        Touch();
    }

    private void ClearRequestReview()
    {
        ReviewingRequest = null;
        RequestDecision = null;
        RequestDraft = new RequestDraft();
    }

    /// <summary>Marks the request as the one last reviewed, so To review comes back to it.</summary>
    public void ReviewOpened(ApprovalKey key)
    {
        AccessOutcome = null;
        LastReviewed = key;
        if (!DecisionInFlight.Contains(key))
        {
            ApprovalErrors.Remove(key);
        }

        Touch();
    }

    /// <summary>Set when the panel should reopen on the list it left rather than on Active.</summary>
    private bool _keepsAccessView;
}

/// <summary>A decision being written on a request's review page. Port of the macOS <c>RequestDraft</c>.</summary>
public sealed class RequestDraft
{
    /// <summary>What was on screen when the reviewer started to decide: the decision is sent for exactly this.</summary>
    public ApprovalRequest? Reviewed { get; set; }

    // One reason per decision: what was typed for a denial never ends up on an approval.
    public string ApproveReason { get; set; } = string.Empty;

    public string DenyReason { get; set; } = string.Empty;
}

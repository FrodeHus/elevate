using System.Text.Json.Serialization;
using Elevate.Core.Support;

namespace Elevate.Core.Models;

/// <summary>
/// What the requester asked for. Only <see cref="Activate"/> can be decided through the APIs;
/// extend and renew requests are listed with a pointer to the portal.
/// </summary>
public enum ApprovalAction { Activate, Extend, Renew, Other }

/// <summary>
/// Names one incoming request. The service's request id alone does not: the same id can come back
/// under another account, tenant or provider, so everything that remembers a request uses this.
/// </summary>
public sealed record ApprovalKey(TenantKey TenantKey, RoleScopeKind Kind, string RequestId);

/// <summary>One activation request waiting for the signed-in user's decision as an approver.</summary>
public sealed record ApprovalRequest
{
    [JsonConstructor]
    public ApprovalRequest(
        string id,
        TenantKey tenantKey,
        RoleScopeKind kind,
        ApprovalAction action,
        string targetName,
        string requesterName,
        string? scopeCaption = null,
        string? justification = null,
        TimeSpan? requestedDuration = null,
        DateTimeOffset? createdAt = null,
        string? decisionRef = null,
        string? targetId = null,
        string? scopePath = null)
    {
        Id = id;
        TenantKey = tenantKey;
        Kind = kind;
        Action = action;
        TargetName = targetName;
        ScopeCaption = scopeCaption;
        RequesterName = requesterName;
        Justification = justification;
        RequestedDuration = requestedDuration;
        CreatedAt = createdAt;
        DecisionRef = decisionRef;
        TargetId = targetId;
        ScopePath = scopePath;
    }

    /// <summary>Request id (Graph) or request name (ARM).</summary>
    public string Id { get; init; }

    public TenantKey TenantKey { get; init; }

    public RoleScopeKind Kind { get; init; }

    public ApprovalAction Action { get; init; }

    /// <summary>Role or group display name; falls back to the id when the service did not expand it.</summary>
    public string TargetName { get; init; }

    /// <summary>Azure scope display, or "member"/"owner" for a group request.</summary>
    public string? ScopeCaption { get; init; }

    /// <summary>Display name or UPN of the requester; falls back to their principal id.</summary>
    public string RequesterName { get; init; }

    public string? Justification { get; init; }

    public TimeSpan? RequestedDuration { get; init; }

    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>Graph: the approval id (equal to the request id). ARM: <c>properties.approvalId</c>.</summary>
    public string? DecisionRef { get; init; }

    /// <summary>The role definition, group or app role id as the service gave it; null when it named none.</summary>
    public string? TargetId { get; init; }

    /// <summary>
    /// Where the role applies, exactly as the service wrote it: the ARM scope, the directory scope,
    /// the group's access id or the application's id. Null when it did not say.
    /// </summary>
    public string? ScopePath { get; init; }

    [JsonIgnore]
    public ApprovalKey Key => new(TenantKey, Kind, Id);

    /// <summary>
    /// Whether the service said exactly what is being asked for. Without both halves two requests
    /// can read the same here, so the portal has to settle it.
    /// </summary>
    [JsonIgnore]
    public bool IsTargetKnown => !string.IsNullOrEmpty(TargetId) && !string.IsNullOrEmpty(ScopePath);

    /// <summary>
    /// Whether Elevate can send a decision: an activation, a target that can be told apart and a
    /// reference to decide on. Everything else is inspected here and decided in the portal.
    /// </summary>
    [JsonIgnore]
    public bool CanDecide => Action == ApprovalAction.Activate && IsTargetKnown && !string.IsNullOrEmpty(DecisionRef);

    /// <summary>The subscription in the scope path; null outside one. Never worked out from a name.</summary>
    [JsonIgnore]
    public string? SubscriptionId => Kind == RoleScopeKind.AzureResource
        ? ArmScope.Segments(ScopePath).FirstOrDefault(s => s.Kind == ArmScopeKind.Subscription)?.Name
        : null;

    /// <summary>Why this request has to be settled in the portal; null when Elevate can decide it.</summary>
    [JsonIgnore]
    public string? PortalReason => Action switch
    {
        ApprovalAction.Extend => "Extensions are decided in the portal. Use the account above.",
        ApprovalAction.Renew => "Renewals are decided in the portal. Use the account above.",
        ApprovalAction.Other => "Elevate does not know this kind of request. Review it in the portal, using the account above.",
        _ when !IsTargetKnown => "The service did not say exactly what this request covers. Check it in the portal, using the account above.",
        _ when !CanDecide => "The service gave no approval reference for this request, so it can only be decided in the portal, using the account above.",
        _ => null,
    };

    /// <summary>
    /// The identifier that tells this target from another with the same name: the ARM path, the
    /// directory scope, the group's id or the application's.
    /// </summary>
    [JsonIgnore]
    public string? ExactReference => Kind == RoleScopeKind.Group ? TargetId : ScopePath == "/" ? null : ScopePath;

    /// <summary>What was asked for, in a word.</summary>
    [JsonIgnore]
    public string ActionTitle => Action switch
    {
        ApprovalAction.Activate => "Activation",
        ApprovalAction.Extend => "Extension",
        ApprovalAction.Renew => "Renewal",
        _ => "Other request",
    };

    /// <summary>
    /// Kind, scope and scope type in words: "Azure · Production / rg-payments · Resource group".
    /// <paramref name="subscriptionName"/> is the name some role told us for <see cref="SubscriptionId"/>;
    /// the id stands in for it.
    /// </summary>
    public string ScopeText(string? subscriptionName = null)
    {
        static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        switch (Kind)
        {
            case RoleScopeKind.EntraDirectory:
                return string.IsNullOrEmpty(ScopePath) ? "Entra ID · Scope not reported"
                    : "Entra ID · " + (ScopePath == "/" ? "Tenant-wide" : $"Scoped to {ScopePath}");
            case RoleScopeKind.AzureResource:
                var last = ArmScope.Segments(ScopePath).LastOrDefault();
                var name = ArmScope.DisplayName(ScopeCaption)
                    ?? (last?.Kind == ArmScopeKind.Subscription ? subscriptionName : null) ?? last?.Name ?? ScopePath;
                if (string.IsNullOrEmpty(name))
                {
                    return "Azure · Scope not reported";
                }

                var parent = last?.Kind is ArmScopeKind.ResourceGroup or ArmScopeKind.Resource && (subscriptionName ?? SubscriptionId) is { } p
                    ? $"{p} / "
                    : string.Empty;
                return $"Azure · {parent}{name} · {Capitalized(ArmScope.Label(last?.Kind ?? ArmScopeKind.Unknown))}";
            case RoleScopeKind.Group:
                var access = ScopePath ?? ScopeCaption;
                return string.IsNullOrEmpty(access) ? "Group · Access not reported" : $"Group · {Capitalized(access)}";
            default:
                return "Application · " + (ScopeCaption ?? ScopePath ?? "Not reported");
        }
    }
}

/// <summary>Which pending requests have not been notified about yet.</summary>
public static class ApprovalDiff
{
    /// <summary>
    /// Requests in <paramref name="current"/> that are not in <paramref name="seen"/>, in input order.
    /// <paramref name="legacyIds"/> are the bare request ids older versions stored: one of those was
    /// announced then and is not again.
    /// </summary>
    public static IReadOnlyList<ApprovalRequest> NewRequests(
        IReadOnlySet<ApprovalKey> seen, IReadOnlySet<string> legacyIds, IEnumerable<ApprovalRequest> current)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(legacyIds);
        ArgumentNullException.ThrowIfNull(current);
        return [.. current.Where(r => !seen.Contains(r.Key) && !legacyIds.Contains(r.Id))];
    }
}

using System.Text.Json.Serialization;
using Elevate.Core;

namespace Elevate.Core.Models;

/// <summary>The activation rules PIM reports for a role.</summary>
public sealed record RolePolicy(
    TimeSpan DefaultDuration,
    TimeSpan MaximumDuration,
    bool RequiresJustification,
    bool RequiresTicket,
    // Key stays "requiresMFA" to match the Swift encoding.
    [property: JsonPropertyName("requiresMFA")] bool RequiresMfa,
    bool RequiresApproval,
    // Conditional Access authentication context id (e.g. "c1") the activation token must carry.
    string? AuthenticationContext = null)
{
    public static readonly RolePolicy ManualDefault = new(
        TimeSpan.FromHours(1), TimeSpan.FromHours(8),
        RequiresJustification: true, RequiresTicket: false, RequiresMfa: false, RequiresApproval: false);
}

public enum RoleSource { Discovered, Manual }

/// <summary>A role the user is eligible to activate.</summary>
public sealed record EligibleRole(
    RoleKey Key,
    string DisplayName,
    RoleSource Source,
    RolePolicy Policy,
    // Secondary caption, e.g. the Azure scope's display name and type. Null for Entra roles.
    string? Detail = null,
    // Name of the group that grants this eligibility; null for a direct eligibility.
    string? ViaGroup = null,
    // Microsoft's privileged flag for the role; false when the service does not say, and for an old cache.
    bool IsPrivileged = false);

public enum AssignmentStatusKind { Active, PendingApproval, PendingProvisioning, Scheduled, Failed }

/// <summary>
/// Swift's <c>ActiveAssignment.Status</c>: four plain cases plus <c>failed(String)</c>.
/// Encoded as Swift synthesises it — <c>{"active":{}}</c>, <c>{"failed":{"_0":"reason"}}</c>.
/// </summary>
[JsonConverter(typeof(AssignmentStatusJsonConverter))]
public sealed record AssignmentStatus
{
    private AssignmentStatus(AssignmentStatusKind kind, string? failureReason)
    {
        Kind = kind;
        FailureReason = failureReason;
    }

    public AssignmentStatusKind Kind { get; }

    /// <summary>Server message carried by <see cref="AssignmentStatusKind.Failed"/>; null otherwise.</summary>
    public string? FailureReason { get; }

    public static readonly AssignmentStatus Active = new(AssignmentStatusKind.Active, null);
    public static readonly AssignmentStatus PendingApproval = new(AssignmentStatusKind.PendingApproval, null);
    public static readonly AssignmentStatus PendingProvisioning = new(AssignmentStatusKind.PendingProvisioning, null);
    public static readonly AssignmentStatus Scheduled = new(AssignmentStatusKind.Scheduled, null);

    public static AssignmentStatus Failed(string reason) => new(AssignmentStatusKind.Failed, reason);
}

/// <summary>How an assignment reaches the account, when the provider said so. Never guessed: null means unknown.</summary>
public sealed record AssignmentSource(bool IsGroup, string? GroupName = null)
{
    public static readonly AssignmentSource Direct = new(false);

    /// <summary>From a PIM <c>memberType</c>; anything but Direct or Group is left unknown.</summary>
    public static AssignmentSource? FromMemberType(string? memberType, string? groupName = null) =>
        memberType?.ToUpperInvariant() switch
        {
            "DIRECT" => Direct,
            "GROUP" => new AssignmentSource(true, groupName),
            _ => null,
        };
}

/// <summary>
/// One row's identity: the entitlement plus the provider's instance. Two activations of the same
/// <see cref="RoleKey"/> (direct and through a group, say) are different rows.
/// </summary>
public readonly record struct AssignmentId(RoleKey RoleKey, string Instance);

/// <summary>A role assignment that currently exists (active, pending, scheduled, or failed).</summary>
public sealed record ActiveAssignment(
    RoleKey RoleKey,
    string? AssignmentId,
    DateTimeOffset StartDateTime,
    DateTimeOffset? EndDateTime,
    AssignmentStatus Status,
    // Stable schedule identity shared by activation requests and refreshed instances.
    string? ScheduleId = null,
    // Originating activation request, retained when the service creates an instance.
    string? ActivationRequestId = null)
{
    /// <summary>
    /// Decoding entry point. Nullable members remain optional in persisted JSON, including states
    /// saved before schedule and activation request identities were tracked.
    /// </summary>
    [JsonConstructor]
    public ActiveAssignment(
        RoleKey roleKey,
        DateTimeOffset startDateTime,
        AssignmentStatus status,
        string? assignmentId = null,
        DateTimeOffset? endDateTime = null,
        string? scheduleId = null,
        string? activationRequestId = null)
        : this(roleKey, assignmentId, startDateTime, endDateTime, status, scheduleId, activationRequestId)
    {
    }

    /// <summary>Direct or through a group, as the provider reported it; null when it did not say.</summary>
    [JsonIgnore]
    public AssignmentSource? Source { get; init; }

    /// <summary>The role's name as the provider gave it with the instance: an active-only row has no eligibility to name it.</summary>
    [JsonIgnore]
    public string? RoleName { get; init; }

    /// <summary>The scope caption the provider gave with the instance, in the eligibility's form.</summary>
    [JsonIgnore]
    public string? ScopeCaption { get; init; }

    /// <summary>
    /// The request id first: it is the one identifier an activation's answer and the refreshed
    /// instance both carry, so the row keeps its identity when the request becomes an instance.
    /// </summary>
    [JsonIgnore]
    public AssignmentId Id => new(RoleKey, ActivationRequestId ?? ScheduleId ?? AssignmentId ?? "");

    /// <summary>Whether <paramref name="other"/> is this same provider instance, by an identifier both carry. Never by label, position or time.</summary>
    public bool IsSameInstance(ActiveAssignment other)
    {
        ArgumentNullException.ThrowIfNull(other);
        static bool Shared(string? a, string? b) => a is not null && a == b;
        return RoleKey == other.RoleKey
            && (Shared(ActivationRequestId, other.ActivationRequestId) || Shared(ScheduleId, other.ScheduleId)
                || Shared(AssignmentId, other.AssignmentId));
    }

    /// <summary>
    /// Whether this activation's window is over by <paramref name="now"/>, whatever the last read
    /// said. A refresh that cannot reach a tenant keeps its known rows; this is what lets a caller
    /// drop the ones that have ended meanwhile. Requests and failures have no window of their own
    /// and never lapse.
    /// </summary>
    public bool HasLapsed(DateTimeOffset now) =>
        Status.Kind is AssignmentStatusKind.Active or AssignmentStatusKind.Scheduled
        && EndDateTime is { } end && end <= now;
}

public sealed record TicketInfo(string Number, string System);

/// <summary>An activation the user asked for.</summary>
public sealed record ActivationRequest(
    RoleKey RoleKey,
    TimeSpan Duration,
    string Justification,
    TicketInfo? Ticket = null,
    // Authentication context the role's policy demands; the coordinator asks for a token carrying it.
    string? AuthenticationContext = null,
    // When the activation should begin; null means immediately.
    DateTimeOffset? StartDateTime = null);

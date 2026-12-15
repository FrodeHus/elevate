using System.Security.Cryptography;
using System.Text;

namespace Elevate.Core.Models;

/// <summary>
/// What an expiry alert may say and do, kept apart from the toast plumbing so both clients and the
/// tests agree on it. Port of the macOS <c>ExpiryAlert</c>.
/// </summary>
public static class ExpiryAlert
{
    /// <summary>Text used when the user hides notification details: no role, tenant, account or package names.</summary>
    public const string PrivateWarningTitle = "Access expires in 5 minutes";
    public const string PrivateExpiredTitle = "Access expired";
    public const string PrivatePackageTitle = "Access package expired";
    public const string PrivateUpdateTitle = "Elevate has an update";
    public const string PrivateBody = "Open Elevate for details.";

    /// <summary>
    /// A stable identity for an assignment's toasts, so a refresh replaces them instead of adding
    /// duplicates. Provider ids first; with none, a short hash of the role key (a scheduled toast's
    /// tag is limited to 64 characters).
    /// </summary>
    public static string Identity(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if ((a.AssignmentId ?? a.ScheduleId ?? a.ActivationRequestId) is { } id)
        {
            return id;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Json.Serialize(a.RoleKey)));
        return "k" + Convert.ToHexString(hash, 0, 12).ToLowerInvariant();
    }

    /// <summary>
    /// Whether an "expires in 5 minutes" alert no longer describes the assignment: it ended, or is
    /// no longer active. An extended assignment (later end) still matches. Opening an outdated alert
    /// must show what changed, never redirect to a same-named role or reactivate.
    /// </summary>
    public static bool IsOutdated(ActiveAssignment? current, DateTimeOffset now) =>
        current is null
        || current.Status.Kind != AssignmentStatusKind.Active
        || (current.EndDateTime is { } end && end <= now);
}

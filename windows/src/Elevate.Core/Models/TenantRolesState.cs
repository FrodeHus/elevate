namespace Elevate.Core.Models;

/// <summary>Stands in for a tenant's role list. Port of the Swift <c>TenantRolesState.Body</c>.</summary>
public enum TenantRolesBody
{
    /// <summary>Never read, and a read is under way: "Checking your roles".</summary>
    Checking,

    /// <summary>Never read and not reading, online: the read failed. Says nothing about how many roles there are.</summary>
    NotChecked,

    /// <summary>Never read, and offline.</summary>
    NotCheckedOffline,

    /// <summary>Every applicable source answered, and none has a role for this account.</summary>
    NoRoles,
}

/// <summary>
/// How far a tenant's roles can be trusted: before the first read, after one that found nothing,
/// after one that failed in part, and offline. Pure, so "no roles" is never claimed from a read that
/// did not finish or a source that failed. Port of the Swift <c>TenantRolesState</c>.
/// </summary>
public sealed record TenantRolesState
{
    public TenantRolesState(bool everRead, bool reading, bool online, int roleCount, IEnumerable<RoleScopeKind> failed,
        bool narrowing, DateTimeOffset? lastRead)
    {
        Failed = [.. failed.OrderBy(k => k.ToString(), StringComparer.Ordinal)];
        LastRead = lastRead;
        if (!everRead)
        {
            Body = reading ? TenantRolesBody.Checking : online ? TenantRolesBody.NotChecked : TenantRolesBody.NotCheckedOffline;
            return;
        }

        Offline = !online;
        // Offline outranks a failure: nothing can be retried until the connection is back.
        if (Offline)
        {
            Failed = [];
        }

        // Zero only when every source answered, online, and nothing narrows the list.
        Body = roleCount == 0 && Failed.Count == 0 && online && !narrowing ? TenantRolesBody.NoRoles : null;
    }

    public TenantRolesBody? Body { get; }

    /// <summary>Saved rows only; changes wait for the connection.</summary>
    public bool Offline { get; }

    /// <summary>Sources that failed this time; the others are current. Empty while offline.</summary>
    public IReadOnlyList<RoleScopeKind> Failed { get; }

    public DateTimeOffset? LastRead { get; }
}

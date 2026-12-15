using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>The three lists of Active access: access held now, what this user asked for, and what waits on them.</summary>
public enum AccessView { Active, Mine, Review }

/// <summary>Which read a list comes from: the assignments read (behind Active and My requests) or the approver read.</summary>
public enum AccessList { Mine, Review }

/// <summary>One list read from one provider, for one account in one tenant. Each succeeds or fails alone.</summary>
public sealed record AccessSource(TenantKey Tenant, RoleScopeKind Kind, AccessList List);

public enum AccessProblemKind
{
    SignIn,

    /// <summary>The account may not read this list. Common and permanent, so it is not reported as a failure.</summary>
    NotPermitted,
    Failed,
}

public sealed record AccessProblem(AccessProblemKind Kind, string? Message = null);

/// <summary>When the rows on screen were read; a failure since then leaves it standing.</summary>
public sealed record AccessSourceState(DateTimeOffset? LastRead, AccessProblem? Problem = null);

/// <summary>What an Active access list says about a part of it that could not be read.</summary>
public sealed record AccessNotice(string Id, string Text);

/// <summary>Why a list has no rows. Only <see cref="Empty"/> means there is nothing: the others could not tell.</summary>
public enum AccessEmptyState { NoMatches, Offline, SignInRequired, Failed, Loading, Empty }

/// <summary>Active access's lists, scope, counts and freshness. Port of <c>AppModel+Access.swift</c>.</summary>
public sealed partial class AppModel
{
    private AccessView _accessView;
    private TenantKey? _accessScope;
    private string? _accessOutcome;

    /// <summary>Per provider list, what was last read and whether the last attempt failed.</summary>
    public Dictionary<AccessSource, AccessSourceState> Sources { get; } = [];

    /// <summary>Counts the approver reads stored per source, so a read that started before a decision can be dropped.</summary>
    internal Dictionary<AccessSource, int> ApprovalReads { get; } = [];

    public AccessView AccessView
    {
        get => _accessView;
        set
        {
            if (SetProperty(ref _accessView, value))
            {
                Touch();
            }
        }
    }

    /// <summary>The account and tenant Active access is narrowed to; null is all of them, as is one no longer tracked.</summary>
    public TenantKey? AccessScope
    {
        get => _accessScope is { } key && Tenant(key) is not null ? key : null;
        set
        {
            _accessScope = value;
            Touch();
        }
    }

    /// <summary>What the last withdraw, cancel or decision did, said above the list until the next.</summary>
    public string? AccessOutcome
    {
        get => _accessOutcome;
        set
        {
            if (SetProperty(ref _accessOutcome, value))
            {
                Touch();
            }
        }
    }

    /// <summary>The request whose review window was opened last; focus returns to its row.</summary>
    public ApprovalKey? LastReviewed { get; internal set; }

    /// <summary>The scope picker's choices in the sidebar's order.</summary>
    public IReadOnlyList<TenantContext> AccessScopeChoices => [.. Identities.SelectMany(i => TenantsFor(i.Id))];

    public string AccessScopeLabel(TenantKey key) =>
        $"{Tenant(key)?.DisplayName ?? key.TenantId} · {Identity(key.IdentityId)?.Upn ?? key.IdentityId}";

    /// <summary>What each list holds in the chosen scope, whatever the search says.</summary>
    public int AccessCount(AccessView view) => view switch
    {
        AccessView.Active => ActiveNowCount(AccessScope),
        AccessView.Mine => Requests(AccessScope).Count(),
        _ => AccessScope is { } key ? AllApprovals.Count(r => r.TenantKey == key) : PendingApprovalCount,
    };

    /// <summary>Requests of this user on their way: scheduled, awaiting approval, provisioning. Not access yet.</summary>
    private IEnumerable<ActiveAssignment> Requests(TenantKey? scope) =>
        ActiveSummary.Order(Active.All.Where(a => a.Status.Kind != AssignmentStatusKind.Active && (scope is not { } s || a.RoleKey.TenantKey == s)));

    // MARK: Freshness

    /// <summary>Why this list cannot be trusted right now, or null when its last read succeeded.</summary>
    public AccessProblem? Problem(AccessSource source) =>
        SignInNeeded.Contains(source.Tenant.IdentityId) ? new AccessProblem(AccessProblemKind.SignIn) : Sources.GetValueOrDefault(source)?.Problem;

    /// <summary>Whether something in this list may be acted on: only what was last read without trouble.</summary>
    public bool CanAct(AccessSource source) => IsOnline && Problem(source) is null;

    public static AccessSource SourceOf(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(a.RoleKey.TenantKey, a.RoleKey.Scope.Kind, AccessList.Mine);
    }

    public static AccessSource SourceOf(ApprovalKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new(key.TenantKey, key.Kind, AccessList.Review);
    }

    /// <summary>"Last read 10:25", for a row that may be out of date; null for a current one.</summary>
    public string? StaleCaption(AccessSource source) =>
        CanAct(source) ? null : Sources.GetValueOrDefault(source)?.LastRead is { } read ? $"Last read {Time(read)}" : "May be out of date";

    public static string Time(DateTimeOffset date)
    {
        var local = date.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("t", System.Globalization.CultureInfo.CurrentCulture) : local.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
    }

    internal void MarkRead(AccessSource source) => Sources[source] = new AccessSourceState(DateTimeOffset.UtcNow);

    internal void MarkFailed(AccessSource source, Exception error)
    {
        if (error is OperationCanceledException)
        {
            return;
        }

        var problem = error is PimException pim
            ? pim.Kind switch
            {
                PimErrorKind.InteractionRequired or PimErrorKind.SignInDeclined or PimErrorKind.ClaimsChallenge => new AccessProblem(AccessProblemKind.SignIn),
                PimErrorKind.ConsentRequired or PimErrorKind.Forbidden or PimErrorKind.PolicyViolation => new AccessProblem(AccessProblemKind.NotPermitted),
                _ => new AccessProblem(AccessProblemKind.Failed, Describe(error)),
            }
            : new AccessProblem(AccessProblemKind.Failed, Describe(error));
        Sources[source] = (Sources.GetValueOrDefault(source) ?? new AccessSourceState(null)) with { Problem = problem };
    }

    /// <summary>Replaces one provider's list, and counts the read so an older one cannot bring back a request decided meanwhile.</summary>
    internal void StoreApprovals(IReadOnlyList<ApprovalRequest> list, AccessSource source)
    {
        if (!Approvals.TryGetValue(source.Tenant, out var byKind))
        {
            byKind = [];
            Approvals[source.Tenant] = byKind;
        }

        byKind[source.Kind] = [.. list];
        ApprovalReads[source] = ApprovalReads.GetValueOrDefault(source) + 1;
        MarkRead(source);
    }

    /// <summary>Refreshes once the tenant is free: a refresh already running would make this one a no-op.</summary>
    internal void RefreshWhenIdle(TenantKey key, RoleScopeKind kind)
    {
        var generation = ConfigGeneration;
        async Task Later()
        {
            for (var i = 0; i < 150 && Busy.Contains(key); i++)
            {
                await Task.Delay(200);
            }

            if (generation == ConfigGeneration)
            {
                await RefreshAsync(key, new HashSet<RoleScopeKind> { kind });
            }
        }

        _ = Later();
    }

    /// <summary>"A", "A and B", "A, B, and C".</summary>
    private static string AndList(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => $"{string.Join(", ", items.Take(items.Count - 1))}, and {items[^1]}",
    };

    // MARK: Notices and empty lists

    private List<AccessSource> AccessSources(AccessView view)
    {
        var list = view == AccessView.Review ? AccessList.Review : AccessList.Mine;
        return [.. Sources.Keys.Where(s => s.List == list && (AccessScope is not { } scope || s.Tenant == scope) && Tenant(s.Tenant) is not null)];
    }

    private bool IsShown(AccessSource source, AccessView view) => view switch
    {
        AccessView.Active => Active.All.Any(a => a.Status.Kind == AssignmentStatusKind.Active && SourceOf(a) == source),
        AccessView.Mine => Active.All.Any(a => a.Status.Kind != AssignmentStatusKind.Active && SourceOf(a) == source),
        _ => Approvals.GetValueOrDefault(source.Tenant)?.GetValueOrDefault(source.Kind) is { Count: > 0 },
    };

    /// <summary>
    /// What could not be read, one line per account and tenant in the sidebar's order. A list the
    /// account may not read is worth a line only while it still shows rows.
    /// </summary>
    public IReadOnlyList<AccessNotice> AccessNotices(AccessView view)
    {
        var sources = AccessSources(view);
        string LastRead(IEnumerable<AccessSource> of) =>
            of.Select(s => Sources.GetValueOrDefault(s)?.LastRead).OfType<DateTimeOffset>().DefaultIfEmpty().Min() is { } min && min != default
                ? $" Showing what was last read at {Time(min)}." : string.Empty;
        if (!IsOnline)
        {
            return [new AccessNotice("offline", $"Offline. Reconnect to make changes.{LastRead(sources)}")];
        }

        var notices = new List<AccessNotice>();
        foreach (var key in AccessScopeChoices.Select(t => t.Key).Where(k => AccessScope is not { } s || k == s))
        {
            var label = AccessScopeLabel(key);
            var mine = sources.Where(s => s.Tenant == key).ToList();
            if (SignInNeeded.Contains(key.IdentityId))
            {
                notices.Add(new AccessNotice(label, $"{label}: sign in again to read this list.{LastRead(mine)}"));
                continue;
            }

            var troubled = mine.Where(s => Sources.GetValueOrDefault(s)?.Problem is { } p && (p.Kind != AccessProblemKind.NotPermitted || IsShown(s, view))).ToList();
            if (troubled.Count == 0)
            {
                continue;
            }

            var kinds = AndList([.. troubled.Select(s => Label(s.Kind)).Distinct().Order(StringComparer.Ordinal)]);
            var signIn = troubled.Any(s => Sources[s].Problem!.Kind == AccessProblemKind.SignIn);
            notices.Add(new AccessNotice(label, $"{label}: {kinds} could not be read{(signIn ? " without signing in" : string.Empty)}.{LastRead(troubled)} Refresh before acting."));
        }

        return notices;
    }

    public AccessEmptyState EmptyState(AccessView view)
    {
        if (IsFiltering && AccessCount(view) > 0)
        {
            return AccessEmptyState.NoMatches;
        }

        if (!IsOnline)
        {
            return AccessEmptyState.Offline;
        }

        var sources = AccessSources(view);
        var problems = sources.Select(Problem).OfType<AccessProblem>().ToList();
        if (problems.Any(p => p.Kind == AccessProblemKind.Failed))
        {
            return AccessEmptyState.Failed;
        }

        if (problems.Any(p => p.Kind == AccessProblemKind.SignIn)
            || AccessScopeChoices.Any(t => (AccessScope is not { } s || t.Key == s) && SignInNeeded.Contains(t.IdentityId)))
        {
            return AccessEmptyState.SignInRequired;
        }

        return sources.Count == 0 ? AccessEmptyState.Loading : AccessEmptyState.Empty;
    }

    /// <summary>Lists the sign-in may not read at all, named where "nothing to review" would otherwise overstate.</summary>
    public int UnreadableKinds(AccessView view) =>
        AccessSources(view).Count(s => Sources.GetValueOrDefault(s)?.Problem?.Kind == AccessProblemKind.NotPermitted);

    /// <summary>The empty list's title and line; null detail for none.</summary>
    public (string Title, string? Detail) EmptyText(AccessView view)
    {
        var state = EmptyState(view);
        var title = state switch
        {
            AccessEmptyState.NoMatches => "No matches",
            AccessEmptyState.Loading => "Reading…",
            AccessEmptyState.Offline => "Offline",
            AccessEmptyState.SignInRequired => "Sign-in required",
            AccessEmptyState.Failed => "Could not read every list",
            _ => view switch { AccessView.Active => "No active access", AccessView.Mine => "No open requests", _ => "All caught up" },
        };
        string? detail = state switch
        {
            AccessEmptyState.NoMatches => "Try a different name or scope. The search covers this list only.",
            AccessEmptyState.Loading => null,
            AccessEmptyState.Offline or AccessEmptyState.SignInRequired or AccessEmptyState.Failed => "Refresh to verify the latest status.",
            _ when view == AccessView.Review && UnreadableKinds(view) is > 0 and var n =>
                $"Nothing waits on you in the lists this sign-in may read. {n} {(n == 1 ? "is" : "are")} not open to it.",
            _ => view switch
            {
                AccessView.Active => AccessScope is null ? "You hold no elevated access right now." : "No elevated access in this tenant right now.",
                AccessView.Mine => "Nothing is awaiting approval, scheduled or being provisioned.",
                _ => "No request is waiting for your decision.",
            },
        };
        return (title, detail);
    }
}

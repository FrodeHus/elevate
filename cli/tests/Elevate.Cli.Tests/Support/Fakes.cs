using Elevate.Core.Auth;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Providers;

namespace Elevate.Cli.Tests.Support;

/// <summary>A token provider that signs in whoever it is told to and never prompts. Port of the Core tests' fake.</summary>
public sealed class FakeTokenProvider : ITokenProvider
{
    private readonly List<Identity> _identities = [];

    public Identity NextSignIn { get; set; } = new("new", "new@x", "New", "home");

    public PimException? SilentError { get; set; }

    public List<string> InteractiveTenants { get; } = [];

    /// <summary>What the token service is said to have reported, per tenant; a tenant not listed has no evidence.</summary>
    public Dictionary<string, IReadOnlyCollection<string>> ReportedScopes { get; } = [];

    public IReadOnlyCollection<string>? GrantedScopes(Identity identity, string tenantId, IReadOnlyList<string> scopes) =>
        ReportedScopes.GetValueOrDefault(tenantId);

    public Task<Identity> SignInAsync(SignInMethod method, CancellationToken ct = default)
    {
        var identity = NextSignIn with { SignInMethod = method };
        _identities.Add(identity);
        return Task.FromResult(identity);
    }

    /// <summary>Every identity signed out, in order, so a test can see which session was discarded.</summary>
    public List<Identity> SignedOut { get; } = [];

    public Task SignOutAsync(Identity identity, CancellationToken ct = default)
    {
        SignedOut.Add(identity);
        _identities.RemoveAll(i => i.Id == identity.Id);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Identity>> IdentitiesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Identity>>([.. _identities]);

    public Task<string> AccessTokenAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, CancellationToken ct = default) =>
        SilentError is { } e ? Task.FromException<string>(e) : Task.FromResult("token");

    public Task<string> AcquireInteractivelyAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, string? claims, CancellationToken ct = default)
    {
        InteractiveTenants.Add(tenantId);
        SilentError = null;
        return Task.FromResult("token");
    }
}

/// <summary>A PIM provider whose eligible roles, assignments and failures the test scripts.</summary>
public sealed class FakeProvider(RoleScopeKind kind) : IPimProvider
{
    public RoleScopeKind Kind { get; } = kind;

    public IReadOnlyList<string> Scopes { get; } = ["scope"];

    public List<EligibleRole> Eligible { get; } = [];

    public List<ActiveAssignment> Assignments { get; } = [];

    public List<ActivationRequest> Activated { get; } = [];

    public List<ActiveAssignment> Deactivated { get; } = [];

    public List<ActiveAssignment> Cancelled { get; } = [];

    public Queue<PimException> Failures { get; } = new();

    public PimException? EligibleError { get; set; }

    public Task<IReadOnlyList<EligibleRole>> EligibleRolesAsync(Identity identity, TenantContext tenant, CancellationToken ct = default) =>
        EligibleError is { } e
            ? Task.FromException<IReadOnlyList<EligibleRole>>(e)
            : Task.FromResult<IReadOnlyList<EligibleRole>>([.. Eligible.Where(r => r.Key.TenantKey == tenant.Key)]);

    public Task<IReadOnlyList<ActiveAssignment>> ActiveAssignmentsAsync(Identity identity, TenantContext tenant, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ActiveAssignment>>([.. Assignments.Where(a => a.RoleKey.TenantKey == tenant.Key)]);

    public Task<RolePolicy> PolicyAsync(EligibleRole role, Identity identity, CancellationToken ct = default) =>
        Task.FromResult(role.Policy);

    public Task<ActiveAssignment> ActivateAsync(ActivationRequest request, Identity identity, CancellationToken ct = default)
    {
        if (Failures.Count > 0)
        {
            return Task.FromException<ActiveAssignment>(Failures.Dequeue());
        }

        Activated.Add(request);
        var now = DateTimeOffset.UtcNow;
        var assignment = request.Justification == "approve-me"
            ? new ActiveAssignment(request.RoleKey, "p", now, null, AssignmentStatus.PendingApproval)
            : new ActiveAssignment(request.RoleKey, "a", now, now + request.Duration, AssignmentStatus.Active);
        Assignments.RemoveAll(a => a.RoleKey == request.RoleKey);
        Assignments.Add(assignment);
        return Task.FromResult(assignment);
    }

    public Task DeactivateAsync(ActiveAssignment assignment, Identity identity, CancellationToken ct = default)
    {
        if (Failures.Count > 0)
        {
            return Task.FromException(Failures.Dequeue());
        }

        Deactivated.Add(assignment);
        Assignments.RemoveAll(a => a.RoleKey == assignment.RoleKey);
        return Task.CompletedTask;
    }

    /// <summary>Runs before a cancel; a test changes what the service holds here, or throws to refuse it.</summary>
    public Action<ActiveAssignment>? OnCancel { get; set; }

    public Task CancelPendingRequestAsync(ActiveAssignment assignment, Identity identity, CancellationToken ct = default)
    {
        try
        {
            OnCancel?.Invoke(assignment);
        }
        catch (Exception e)
        {
            return Task.FromException(e);
        }

        Cancelled.Add(assignment);
        Assignments.RemoveAll(a => a.RoleKey == assignment.RoleKey);
        return Task.CompletedTask;
    }
}

public sealed class FakeApprovalProvider(RoleScopeKind kind) : IApprovalProvider
{
    public RoleScopeKind Kind { get; } = kind;

    public IReadOnlyList<string> Scopes { get; } = ["scope"];

    public List<ApprovalRequest> Pending { get; } = [];

    public List<(string Id, bool Approve, string Justification)> Decisions { get; } = [];

    public Queue<PimException> ReadFailures { get; } = new();

    public Queue<PimException> DecideFailures { get; } = new();

    public Task<IReadOnlyList<ApprovalRequest>> PendingApprovalsAsync(Identity identity, TenantContext tenant, CancellationToken ct = default) =>
        ReadFailures.Count > 0
            ? Task.FromException<IReadOnlyList<ApprovalRequest>>(ReadFailures.Dequeue())
            : Task.FromResult<IReadOnlyList<ApprovalRequest>>([.. Pending.Where(p => p.TenantKey == tenant.Key)]);

    public Task DecideAsync(ApprovalRequest request, bool approve, string justification, Identity identity, CancellationToken ct = default)
    {
        if (DecideFailures.Count > 0)
        {
            return Task.FromException(DecideFailures.Dequeue());
        }

        Decisions.Add((request.Id, approve, justification));
        Pending.RemoveAll(p => p.Key == request.Key);
        return Task.CompletedTask;
    }
}

/// <summary>An HTTP client that answers nothing; the session under test talks to fakes, never the network.</summary>
public sealed class NoHttpClient : IHttpClient
{
    public Task<HttpResponseData> SendAsync(HttpRequestData request, CancellationToken ct) =>
        Task.FromException<HttpResponseData>(new PimException(PimErrorKind.Network, "no network in tests"));
}

/// <summary>An access package provider whose lists and failures the test scripts.</summary>
public sealed class FakeAccessPackageProvider : IAccessPackageProvider
{
    public IReadOnlyList<string> Scopes { get; } = ["scope"];

    public List<AccessPackage> Packages { get; } = [];

    public List<AccessPackageRequest> Requests { get; } = [];

    public List<AccessPackageAssignment> Assignments { get; } = [];

    public Dictionary<string, List<PolicyRequirement>> Requirements { get; } = new(StringComparer.Ordinal);

    public List<(string PackageId, string? PolicyId, string Justification)> Requested { get; } = [];

    public List<string> Cancelled { get; } = [];

    /// <summary>Thrown by every read while set.</summary>
    public PimException? ReadError { get; set; }

    public Task<IReadOnlyList<AccessPackage>> RequestablePackagesAsync(Identity identity, string tenantId, CancellationToken ct = default) =>
        ReadError is { } e ? Task.FromException<IReadOnlyList<AccessPackage>>(e) : Task.FromResult<IReadOnlyList<AccessPackage>>([.. Packages]);

    public Task<IReadOnlyList<AccessPackageRequest>> MyRequestsAsync(Identity identity, string tenantId, CancellationToken ct = default) =>
        ReadError is { } e ? Task.FromException<IReadOnlyList<AccessPackageRequest>>(e) : Task.FromResult<IReadOnlyList<AccessPackageRequest>>([.. Requests]);

    public Task<IReadOnlyList<AccessPackageAssignment>> MyAssignmentsAsync(Identity identity, string tenantId, CancellationToken ct = default) =>
        ReadError is { } e ? Task.FromException<IReadOnlyList<AccessPackageAssignment>>(e) : Task.FromResult<IReadOnlyList<AccessPackageAssignment>>([.. Assignments]);

    public Task<IReadOnlyList<PolicyRequirement>> RequirementsAsync(string packageId, Identity identity, string tenantId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PolicyRequirement>>(Requirements.TryGetValue(packageId, out var list) ? [.. list] : []);

    public Task<AccessPackageRequest> RequestAsync(string packageId, string? policyId, string justification, Identity identity, string tenantId, CancellationToken ct = default)
    {
        Requested.Add((packageId, policyId, justification));
        var created = new AccessPackageRequest("req-new", packageId, Packages.FirstOrDefault(p => p.Id == packageId)?.DisplayName ?? packageId,
            "userAdd", AccessPackageRequestState.Submitted, "Accepted", justification, DateTimeOffset.UtcNow, null, policyId);
        Requests.Add(created);
        return Task.FromResult(created);
    }

    public Task CancelAsync(string requestId, Identity identity, string tenantId, CancellationToken ct = default)
    {
        Cancelled.Add(requestId);
        Requests.RemoveAll(r => r.Id == requestId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Routes requests by HTTP method plus a substring of the URL; the last matching registration
/// wins, and every request is recorded. Port of the Core tests' stub, for the CLI tests that need
/// an unauthenticated lookup (tenant resolution) to answer.
/// </summary>
public sealed class StubHttpClient : IHttpClient
{
    private sealed record Route(string Method, string UrlContains, HttpResponseData Response);

    private readonly List<Route> _routes = [];
    private readonly List<HttpRequestData> _requests = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<HttpRequestData> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public void On(string method, string urlContains, string body, int status = 200)
    {
        lock (_gate)
        {
            _routes.Add(new Route(method, urlContains, new HttpResponseData(status, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes(body))));
        }
    }

    public Task<HttpResponseData> SendAsync(HttpRequestData request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        Route? route;
        lock (_gate)
        {
            _requests.Add(request);
            route = _routes.FindLast(r => r.Method == request.Method && request.Url.AbsoluteUri.Contains(r.UrlContains, StringComparison.Ordinal));
        }

        return Task.FromResult(route?.Response
            ?? new HttpResponseData(599, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes($"no stub for {request.Method} {request.Url.AbsoluteUri}")));
    }
}

/// <summary>
/// An HTTP client that never answers until <paramref name="ct"/> is cancelled — for proving a
/// deadline actually bounds a fetch rather than trusting whatever timeout the caller's own token
/// carries. Honours cancellation properly, unlike a client that just sleeps past a fixed delay.
/// </summary>
public sealed class HangingHttpClient : IHttpClient
{
    public async Task<HttpResponseData> SendAsync(HttpRequestData request, CancellationToken ct)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        throw new OperationCanceledException(ct); // unreachable: Task.Delay throws first
    }
}

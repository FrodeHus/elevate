using Elevate.Cli.Commands;
using Elevate.Cli.Infrastructure;
using Elevate.Cli.Selection;
using Elevate.Cli.Session;
using Elevate.Cli.Tests.Support;
using Elevate.Core.Models;
using FluentAssertions;

namespace Elevate.Cli.Tests;

public class ApprovalDecisionTests
{
    private static readonly TenantContext Fabrikam = new("id1", "t2", "Fabrikam", TenantSource.Home);

    private static ApprovalRequest Request(string id, TenantKey tenant, RoleScopeKind kind = RoleScopeKind.EntraDirectory,
        ApprovalAction action = ApprovalAction.Activate, string scopePath = "/", DateTimeOffset? createdAt = null, string requester = "Sam") =>
        new(id, tenant, kind, action, "Global Reader", requester, createdAt: createdAt, decisionRef: id, targetId: "r1", scopePath: scopePath);

    private static async Task<TestSession> WithPending(params ApprovalRequest[] requests)
    {
        var t = new TestSession();
        t.Session.State.UpsertTenant(Fabrikam);
        foreach (var r in requests)
        {
            (r.Kind == RoleScopeKind.Group ? t.GroupApprovals : t.EntraApprovals).Pending.Add(r);
        }

        await t.Session.RefreshAllAsync();
        return t;
    }

    [Fact]
    public async Task SameIdUnderTwoTenantsAndTwoProvidersIsThreeRequests()
    {
        using var t = await WithPending(
            Request("same", TestSession.Tenant.Key), Request("same", Fabrikam.Key), Request("same", TestSession.Tenant.Key, RoleScopeKind.Group, scopePath: "member"));

        var all = t.Session.ApprovalsOrdered;
        all.Should().HaveCount(3);
        all.Select(ShortId.For).Should().OnlyHaveUniqueItems();

        var ambiguous = () => ApprovalCommands.Resolve(t.Session, ["same"]);
        ambiguous.Should().Throw<CliException>().Which.Message.Should()
            .Contain("matches 3 requests").And.Contain("Contoso · alex@contoso.com").And.Contain("Fabrikam · alex@contoso.com");
        var byName = () => ApprovalCommands.Resolve(t.Session, ["Sam"]);
        byName.Should().Throw<CliException>();
        foreach (var r in all)
        {
            ApprovalCommands.Resolve(t.Session, [ShortId.For(r)]).Should().ContainSingle().Which.Key.Should().Be(r.Key);
        }
    }

    [Fact]
    public async Task DecidingOneLeavesTheOthersWithTheSameId()
    {
        using var t = await WithPending(Request("same", TestSession.Tenant.Key), Request("same", Fabrikam.Key));
        var fabrikam = t.Session.ApprovalsOrdered.Single(r => r.TenantKey == Fabrikam.Key);

        var chosen = ApprovalCommands.Resolve(t.Session, [ShortId.For(fabrikam)]);
        (await t.Session.DecideAsync(chosen.Single(), approve: true, null)).Should().BeTrue();

        t.Session.ApprovalsOrdered.Should().ContainSingle().Which.TenantKey.Should().Be(TestSession.Tenant.Key);
        t.EntraApprovals.Pending.Should().ContainSingle().Which.TenantKey.Should().Be(TestSession.Tenant.Key);
    }

    [Fact]
    public async Task OldestFirstWithMissingTimeFirstAndTenantTiebreak()
    {
        var now = DateTimeOffset.UtcNow;
        using var t = await WithPending(
            Request("b", Fabrikam.Key, createdAt: now.AddHours(-1)),
            Request("a", TestSession.Tenant.Key, createdAt: now.AddHours(-1)),
            Request("c", TestSession.Tenant.Key, createdAt: now.AddHours(-2)),
            Request("d", Fabrikam.Key));

        t.Session.ApprovalsOrdered.Select(r => r.Id).Should().Equal("d", "c", "a", "b");
        Rendering.Views.Submitted(t.Session.ApprovalsOrdered[0], now).Should().Be("Time unavailable");
    }

    [Fact]
    public async Task BlankDenialIsRefusedAndNothingSent()
    {
        using var t = await WithPending(Request("req1", TestSession.Tenant.Key));

        var deny = () => t.Session.DecideAsync(t.Session.ApprovalsOrdered.Single(), approve: false, "   ");

        await deny.Should().ThrowAsync<PimException>().WithMessage("A denial needs a reason.");
        t.EntraApprovals.Decisions.Should().BeEmpty();
    }

    [Fact]
    public async Task PortalOnlyRequestIsRefusedWithTheLinkAndNothingSent()
    {
        using var t = await WithPending(
            Request("ext", TestSession.Tenant.Key, action: ApprovalAction.Extend),
            new ApprovalRequest("noref", TestSession.Tenant.Key, RoleScopeKind.EntraDirectory, ApprovalAction.Activate, "Global Reader", "Kim", targetId: "r1", scopePath: "/"));

        foreach (var request in t.Session.ApprovalsOrdered)
        {
            var approve = () => t.Session.DecideAsync(request, approve: true, null);
            (await approve.Should().ThrowAsync<PimException>()).Which.Message.Should()
                .Contain(request.PortalReason!).And.Contain("https://entra.microsoft.com/t1");
        }

        t.EntraApprovals.Decisions.Should().BeEmpty();
    }

    [Fact]
    public async Task VanishedOnReReadIsNoLongerPendingAndNothingSent()
    {
        using var t = await WithPending(Request("req1", TestSession.Tenant.Key));
        var request = t.Session.ApprovalsOrdered.Single();
        t.EntraApprovals.Pending.Clear();

        (await t.Session.DecideAsync(request, approve: true, null)).Should().BeFalse();

        t.EntraApprovals.Decisions.Should().BeEmpty();
        t.Session.ApprovalsOrdered.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangedScopeOnReReadIsRefused()
    {
        using var t = await WithPending(Request("req1", TestSession.Tenant.Key));
        var request = t.Session.ApprovalsOrdered.Single();
        t.EntraApprovals.Pending[0] = request with { ScopePath = "/administrativeUnits/au1" };

        var approve = () => t.Session.DecideAsync(request, approve: true, null);

        await approve.Should().ThrowAsync<PimException>().WithMessage(ElevateSession.RequestChanged);
        t.EntraApprovals.Decisions.Should().BeEmpty();
    }

    [Fact]
    public async Task FailedCheckSendsNothing()
    {
        using var t = await WithPending(Request("req1", TestSession.Tenant.Key));
        t.EntraApprovals.ReadFailures.Enqueue(new PimException(PimErrorKind.Network, "offline"));

        var approve = () => t.Session.DecideAsync(t.Session.ApprovalsOrdered.Single(), approve: true, null);

        await approve.Should().ThrowAsync<PimException>().WithMessage("Nothing was sent*");
        t.EntraApprovals.Decisions.Should().BeEmpty();
    }

    [Fact]
    public async Task SendFailureIsCheckedAgain()
    {
        using var t = await WithPending(Request("req1", TestSession.Tenant.Key));
        var request = t.Session.ApprovalsOrdered.Single();
        t.EntraApprovals.DecideFailures.Enqueue(new PimException(PimErrorKind.Unexpected, "Service unavailable"));

        var deny = () => t.Session.DecideAsync(request, approve: false, "no");
        await deny.Should().ThrowAsync<PimException>().WithMessage("Service unavailable. The request is still pending.");
        t.EntraApprovals.Decisions.Should().BeEmpty();
        t.Session.ApprovalsOrdered.Should().ContainSingle("it is still there to decide again");
    }

    [Fact]
    public void OldSettingsWithALastReasonStillLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "elevate-cli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "lastApprovalJustification": "for Sam", "clientId": "abc" }""");

        new CliSettings(dir, Core.Managed.ManagedConfiguration.None).ClientId.Should().Be("abc");
        typeof(CliSettings).GetProperty("LastApprovalJustification").Should().BeNull("a reason is never carried to the next decision");
    }

    // MARK: Withdraw and cancel schedule

    [Fact]
    public async Task WithdrawReadsAgainAndSendsNothingWhenNoLongerPending()
    {
        using var t = new TestSession();
        var key = TestSession.EntraKey("r1");
        var now = DateTimeOffset.UtcNow;
        t.Entra.Assignments.Add(new ActiveAssignment(key, "p", now, null, AssignmentStatus.PendingApproval));
        await t.Session.RefreshAllAsync();
        t.Entra.Assignments[0] = new ActiveAssignment(key, "p", now, now.AddHours(1), AssignmentStatus.Active);

        (await t.Session.CancelPendingAsync(key)).Should().Be(ElevateSession.NoLongerPending);
        t.Entra.Cancelled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithdrawStillPendingCancels()
    {
        using var t = new TestSession();
        var key = TestSession.EntraKey("r1");
        t.Entra.Assignments.Add(new ActiveAssignment(key, "p", DateTimeOffset.UtcNow, null, AssignmentStatus.PendingApproval));
        await t.Session.RefreshAllAsync();

        (await t.Session.CancelPendingAsync(key)).Should().BeNull();
        t.Entra.Cancelled.Should().ContainSingle();
    }

    [Fact]
    public async Task StartedScheduleIsNeverCancelledOrDeactivated()
    {
        using var t = new TestSession();
        var key = TestSession.EntraKey("r1");
        var start = DateTimeOffset.UtcNow.AddHours(1);
        t.Entra.Assignments.Add(new ActiveAssignment(key, "s", start, start.AddHours(1), AssignmentStatus.Scheduled));
        await t.Session.RefreshAllAsync();

        t.Entra.Assignments[0] = new ActiveAssignment(key, "s", start, start.AddHours(1), AssignmentStatus.Active);
        (await t.Session.CancelPendingAsync(key)).Should().Be(ElevateSession.ScheduleStarted);

        t.Entra.Assignments[0] = new ActiveAssignment(key, "s", start, start.AddHours(1), AssignmentStatus.Scheduled);
        t.Session.Clock = () => start.AddMinutes(1);
        (await t.Session.CancelPendingAsync(key)).Should().Be(ElevateSession.ScheduleStarted);

        t.Entra.Cancelled.Should().BeEmpty();
        t.Entra.Deactivated.Should().BeEmpty();
        var deactivate = () => t.Session.DeactivateAsync(key);
        await deactivate.Should().ThrowAsync<PimException>("plain deactivate refuses a schedule");
        t.Entra.Deactivated.Should().BeEmpty();
    }

    [Fact]
    public async Task RefusedCancelFallsBackOnlyWhileStillWaiting()
    {
        using var t = new TestSession();
        var key = TestSession.EntraKey("r1");
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var scheduled = new ActiveAssignment(key, "s", start, start.AddHours(1), AssignmentStatus.Scheduled);
        t.Entra.Assignments.Add(scheduled);
        await t.Session.RefreshAllAsync();

        // Refused, and it started meanwhile: nothing more is sent.
        t.Entra.OnCancel = _ =>
        {
            t.Entra.Assignments[0] = scheduled with { Status = AssignmentStatus.Active };
            throw new PimException(PimErrorKind.Unexpected, "refused");
        };
        (await t.Session.CancelPendingAsync(key)).Should().Be(ElevateSession.ScheduleStarted);
        t.Entra.Deactivated.Should().BeEmpty();

        // Refused while it still waits: the deactivation path ends the schedule.
        t.Entra.Assignments[0] = scheduled;
        t.Entra.OnCancel = _ => throw new PimException(PimErrorKind.Unexpected, "refused");
        (await t.Session.CancelPendingAsync(key)).Should().BeNull();
        t.Entra.Deactivated.Should().ContainSingle();

        // Refused within a minute of the start: a deactivation could land after it, so none is sent.
        t.Entra.Assignments.Clear();
        t.Entra.Assignments.Add(scheduled);
        await t.Session.RefreshAllAsync();
        t.Session.Clock = () => start.AddSeconds(-30);
        (await t.Session.CancelPendingAsync(key)).Should().Be(ElevateSession.ScheduleTooClose);

        // A network failure may have delivered the cancel: no fallback either.
        t.Session.Clock = () => DateTimeOffset.UtcNow;
        t.Entra.OnCancel = _ => throw new PimException(PimErrorKind.Network, "lost");
        await t.Session.Invoking(s => s.CancelPendingAsync(key)).Should().ThrowAsync<PimException>();
        t.Entra.Deactivated.Should().ContainSingle();
    }
}

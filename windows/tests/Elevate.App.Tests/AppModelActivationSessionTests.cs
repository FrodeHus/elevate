using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelActivationSessionTests
{
    private static readonly RoleKey A = Sample.EntraKey;
    private static readonly RoleKey B = Sample.AzureKey;

    private static RolePolicy Policy(bool justification = false, bool ticket = false) =>
        new(TimeSpan.FromHours(1), TimeSpan.FromHours(4), justification, ticket, false, false);

    private static EligibleRole Role(RoleKey key, string name, RolePolicy? policy = null) =>
        new(key, name, RoleSource.Discovered, policy ?? Policy());

    /// <summary>A model with two roles. The Graph accepts a self-activation unless told to refuse it.</summary>
    private static async Task<(TestModel Test, StubHttpClient Http)> ModelAsync(bool refuse = false, Exception? throws = null)
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        if (throws is not null)
        {
            http.On("POST", "roleAssignmentScheduleRequests", (_, _) => throw throws);
        }
        else if (refuse)
        {
            http.On("POST", "roleAssignmentScheduleRequests", """{"error":{"code":"BadRequest","message":"no"}}""", 400);
        }
        else
        {
            http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        }

        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var test = await TestModel.BootstrappedAsync(state, http: http, online: true);
        test.Model.Roles[Sample.TenantKey] = [Role(A, "Global Reader"), Role(B, "Owner")];
        test.Model.LastRefresh = DateTimeOffset.UtcNow;
        test.Model.ActivationInEffectHold = TimeSpan.Zero;
        return (test, http);
    }

    private static int Posts(StubHttpClient http) =>
        http.RequestsMatching("roleAssignmentScheduleRequests").Count(r => r.Method == "POST");

    // Lifecycle

    [Fact]
    public async Task ASessionStartsFromTheRememberedReasonAndDuration()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.State.Remember(A, "on call", TimeSpan.FromHours(8));
        var session = test.Model.ActivationSessionFor(A)!;
        session.Justification.Should().Be("on call");
        session.Duration.Should().Be(TimeSpan.FromHours(4), "it is capped at the policy maximum");
        test.Model.ActivationSessionFor(B)!.Duration.Should().Be(TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task TheSameSessionIsReturnedUntilItIsCancelled()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        var first = test.Model.ActivationSessionFor(A);
        test.Model.ActivationSessionFor(A).Should().BeSameAs(first);
        test.Model.CancelActivation(A);
        test.Model.ActivationSessionFor(A).Should().NotBeSameAs(first);
    }

    [Fact]
    public async Task AnUnknownRoleHasNoSessionAndDoesNotExpand()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ActivationSessionFor(Sample.GroupKey).Should().BeNull();
        test.Model.ExpandActivation(Sample.GroupKey, ActivationCardPlace.RoleList);
        test.Model.ExpandedActivation.Should().BeNull();
    }

    [Fact]
    public async Task ExpandingAnotherRowCollapsesTheFirstAndKeepsItsDraft()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed";
        test.Model.ExpandActivation(B, ActivationCardPlace.RoleList);
        test.Model.ExpandedActivation.Should().Be(new ActivationCardHost(B, ActivationCardPlace.RoleList));
        test.Model.ActivationSessions[A].Justification.Should().Be("typed");
    }

    [Fact]
    public async Task TheCardOpensOnlyUnderTheClickedRow()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.ActiveNow);
        test.Model.ExpandedActivation.Should().Be(new ActivationCardHost(A, ActivationCardPlace.ActiveNow));
        test.Model.ActivationSessions.Should().HaveCount(1);
    }

    [Fact]
    public async Task ClosingThePanelKeepsTheDraftAndTheExpansion()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed";
        test.Model.PanelClosed();
        test.Model.ExpandedActivation!.Value.Key.Should().Be(A);
        test.Model.ActivationSessions[A].Justification.Should().Be("typed");
    }

    [Fact]
    public async Task CollapsingKeepsTheSession()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.CollapseActivation();
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions.Should().ContainKey(A);
    }

    [Fact]
    public async Task CancelDropsADraftButNotARunningSession()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Running = true;
        test.Model.CancelActivation(A);
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions.Should().ContainKey(A);
        test.Model.ActivationSessions[A].Running = false;
        test.Model.CancelActivation(A);
        test.Model.ActivationSessions.Should().NotContainKey(A);
    }

    [Fact]
    public async Task EscapeCancelsTheCardBeforeTheFilter()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.SearchQuery = "x";
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationCardOnScreen = test.Model.ExpandedActivation;
        test.Model.HandleEscape().Should().BeTrue();
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions.Should().NotContainKey(A);
        test.Model.SearchQuery.Should().Be("x");
    }

    [Fact]
    public async Task EnteringSelectModeCollapsesTheCardAndBlocksExpanding()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.SelectMode = true;
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions.Should().ContainKey(A);
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ExpandedActivation.Should().BeNull();
    }

    [Fact]
    public void CanSubmitFollowsThePolicyAndTheClock()
    {
        var now = DateTimeOffset.Now;
        var session = new ActivationSession(Role(A, "R", Policy(justification: true, ticket: true)), TimeSpan.FromHours(1), " ");
        session.CanSubmit(false, now).Should().BeFalse();
        session.Justification = "why";
        session.CanSubmit(false, now).Should().BeFalse("the ticket is still missing");
        session.TicketNumber = "INC-1";
        session.CanSubmit(false, now).Should().BeTrue();
        session.ScheduleStart = true;
        session.StartAt = now.AddSeconds(-1);
        session.CanSubmit(false, now).Should().BeFalse("the start slipped into the past");
        session.CanSubmit(true, now).Should().BeTrue("scheduling is ignored on an Extend");
        session.ScheduleStart = false;
        session.Running = true;
        session.CanSubmit(false, now).Should().BeFalse();
    }

    // Submit

    [Fact]
    public async Task ASuccessfulActivationDropsTheSessionAndCollapsesTheCard()
    {
        var (test, http) = await ModelAsync();
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        await test.Model.SubmitActivationAsync(A);
        Posts(http).Should().Be(1);
        test.Model.ActivationSessions.Should().NotContainKey(A);
        test.Model.ExpandedActivation.Should().BeNull();
    }

    [Fact]
    public async Task AFailureKeepsTheCardOpenWithTheDraftAndTheError()
    {
        var (test, _) = await ModelAsync(refuse: true);
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed";
        await test.Model.SubmitActivationAsync(A);
        var session = test.Model.ActivationSessions[A];
        session.Failed.Should().BeTrue();
        session.Running.Should().BeFalse();
        session.Justification.Should().Be("typed");
        test.Model.ExpandedActivation!.Value.Key.Should().Be(A);
    }

    [Fact]
    public async Task AnExceptionIsAFailureOnTheSessionNotACrash()
    {
        var (test, _) = await ModelAsync(throws: new InvalidOperationException("boom"));
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        await test.Model.SubmitActivationAsync(A);
        var session = test.Model.ActivationSessions[A];
        session.Failed.Should().BeTrue();
        session.Running.Should().BeFalse();
    }

    [Fact]
    public async Task ACollapsedActivationThatFailsDoesNotReExpandOrDisturbAnotherCard()
    {
        var (test, _) = await ModelAsync(refuse: true);
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ExpandActivation(B, ActivationCardPlace.RoleList);
        await test.Model.SubmitActivationAsync(A);
        test.Model.ExpandedActivation.Should().Be(new ActivationCardHost(B, ActivationCardPlace.RoleList));
        test.Model.ActivationSessions[A].Failed.Should().BeTrue();
    }

    [Fact]
    public async Task FinishingOffScreenNotifiesSuccessIncluded()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.PanelClosed();
        await test.Model.SubmitActivationAsync(A);
        test.Notifier.Posted.Should().ContainSingle().Which.Title.Should().Be("Global Reader");
    }

    [Fact]
    public async Task FinishingOnScreenDoesNotNotify()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationCardOnScreen = test.Model.ExpandedActivation; // what the form reports while it is drawn
        await test.Model.SubmitActivationAsync(A);
        test.Notifier.Posted.Should().BeEmpty();
    }

    [Fact]
    public async Task ASecondSubmitWhileRunningMakesNoSecondRequest()
    {
        var (test, http) = await ModelAsync();
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        await Task.WhenAll(test.Model.SubmitActivationAsync(A), test.Model.SubmitActivationAsync(A));
        Posts(http).Should().Be(1);
    }

    [Fact]
    public async Task SubmitIsIgnoredWhenNotSubmittable()
    {
        var (test, http) = await ModelAsync();
        using var __ = test;
        test.Model.Roles[Sample.TenantKey] = [Role(A, "Global Reader", Policy(justification: true))];
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        await test.Model.SubmitActivationAsync(A);
        Posts(http).Should().Be(0);
        test.Model.ActivationSessions[A].Result.Should().BeNull();
    }

    [Fact]
    public async Task ARoleActivatedAnotherWayDropsItsDraft()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed";
        await test.Model.ActivateAsync([new ActivationRequest(A, TimeSpan.FromHours(1), "elsewhere")]);
        test.Model.ActivationSessions.Should().NotContainKey(A);
        test.Model.ExpandedActivation.Should().BeNull();
    }

    [Fact]
    public async Task ARoleThatLeftTheListLosesItsCardButARunningOneSurvives()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessionFor(B)!.Running = true;
        test.Model.Roles[Sample.TenantKey] = [];
        test.Model.PruneActivationSessions();
        test.Model.ActivationSessions.Should().NotContainKey(A);
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions.Should().ContainKey(B);
    }

    // Window

    [Fact]
    public async Task OpeningTheWindowCollapsesTheCardAndKeepsTheSession()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed";
        test.Model.ActivationWindowOpened(A);
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions[A].Justification.Should().Be("typed");
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ExpandedActivation.Should().BeNull("the role's form is in its window");
    }

    [Fact]
    public async Task ClosingTheWindowDropsADraftButNotARunningSession()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ActivationWindowOpened(A);
        test.Model.ActivationSessions[A].Running = true;
        test.Model.ActivationWindowClosed(A);
        test.Model.ActivationSessions.Should().ContainKey(A);
        test.Model.ActivationSessions[A].Running = false;
        test.Model.ActivationWindowOpened(A);
        test.Model.ActivationWindowClosed(A);
        test.Model.ActivationSessions.Should().NotContainKey(A);
    }

    [Fact]
    public async Task AFailureInTheWindowDoesNotExpandACardOrNotify()
    {
        var (test, _) = await ModelAsync(refuse: true);
        using var __ = test;
        test.Model.ActivationWindowOpened(A);
        await test.Model.SubmitActivationAsync(A);
        test.Model.ExpandedActivation.Should().BeNull();
        test.Model.ActivationSessions[A].Failed.Should().BeTrue();
        test.Notifier.Posted.Should().BeEmpty();
    }

    // Review fixes

    /// <summary>
    /// Extend deactivates first. When the re-activation then fails the role is no longer active, so the
    /// "Active now" row that hosted the card is gone: the card must not count as on screen.
    /// </summary>
    [Fact]
    public async Task AFailedExtendWhoseRowIsGoneClosesTheCardAndNotifies()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", request =>
        {
            var body = System.Text.Encoding.UTF8.GetString(request.Body ?? []);
            return body.Contains("selfDeactivate", StringComparison.Ordinal)
                ? new HttpResponseData(201, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes("""{"id":"req-2","status":"Revoked","action":"selfDeactivate"}"""))
                : new HttpResponseData(400, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes("""{"error":{"code":"BadRequest","message":"no"}}"""));
        });
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true);
        test.Model.Roles[Sample.TenantKey] = [Role(A, "Global Reader")];
        test.Model.LastRefresh = DateTimeOffset.UtcNow;
        test.Model.Active[A] = Sample.Assignment(A);
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.ActiveNow);
        await test.Model.SubmitActivationAsync(A);
        test.Model.Assignment(A).Should().BeNull();
        test.Model.ActivationSessions[A].Failed.Should().BeTrue();
        test.Model.ExpandedActivation.Should().BeNull();
        test.Notifier.Posted.Should().ContainSingle();
    }

    [Fact]
    public async Task AnOpenCardWhoseRowIsNotShownNotifies()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.PanelOpened();
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList); // expanded, but filtered or tabbed away
        await test.Model.SubmitActivationAsync(A);
        test.Notifier.Posted.Should().ContainSingle();
    }

    [Fact]
    public async Task AFailedDraftPrunedOnARefreshLeavesANotice()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Result = new ActivationResult.Failed(new PimException(PimErrorKind.NotEligible));
        test.Model.Roles[Sample.TenantKey] = [];
        test.Model.PruneActivationSessions(reportingFailures: true);
        test.Model.ActivationSessions.Should().NotContainKey(A);
        test.Model.Notice.Should().StartWith("Global Reader: ");
    }

    [Fact]
    public async Task RemovingATenantDropsItsDraftsAndCard()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.RemoveTenant(Sample.TenantKey);
        test.Model.ActivationSessions.Should().BeEmpty();
        test.Model.ExpandedActivation.Should().BeNull();
    }

    [Fact]
    public async Task ExpandingADraftMovesAStaleStartForward()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        var session = test.Model.ActivationSessionFor(A)!;
        session.ScheduleStart = true;
        session.StartAt = DateTimeOffset.Now.AddMinutes(-1);
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        session.StartAt.Should().BeAfter(DateTimeOffset.Now);
    }

    // Code review

    [Fact]
    public async Task EscapeLeavesAFormThatIsNotOnScreen()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        test.Model.SearchQuery = "x";
        test.Model.ExpandActivation(A, ActivationCardPlace.RoleList);
        test.Model.ActivationSessions[A].Justification = "typed"; // the form is open elsewhere, not drawn here
        test.Model.HandleEscape().Should().BeTrue();
        test.Model.SearchQuery.Should().BeEmpty();
        test.Model.ActivationSessions[A].Justification.Should().Be("typed");
    }

    /// <summary>Extend deactivates first, which takes the role out of Active: its row must stay while the form runs.</summary>
    [Fact]
    public async Task ARunningExtendKeepsItsRowInActiveNow()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        var session = test.Model.ActivationSessionFor(A)!;
        session.Extending = Sample.Assignment(A);
        session.Running = true;
        test.Model.ActiveRows(null).Should().Contain(a => a.RoleKey == A);
        session.Running = false;
        test.Model.ActiveRows(null).Should().NotContain(a => a.RoleKey == A);
    }

    [Fact]
    public async Task ARefreshGivesADraftTheRolesNewPolicy()
    {
        var (test, _) = await ModelAsync();
        using var __ = test;
        var session = test.Model.ActivationSessionFor(A)!;
        session.Duration = TimeSpan.FromHours(4);
        var stricter = new RolePolicy(TimeSpan.FromHours(1), TimeSpan.FromHours(2), true, true, false, false);
        test.Model.Roles[Sample.TenantKey] = [Role(A, "Global Reader", stricter)];
        test.Model.PruneActivationSessions();
        session.NeedsTicket.Should().BeTrue();
        session.Duration.Should().Be(TimeSpan.FromHours(2));
    }
}

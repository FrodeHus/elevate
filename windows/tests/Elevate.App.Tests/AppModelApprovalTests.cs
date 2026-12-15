using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelApprovalTests
{
    private const string EntraApprover = "directory/roleAssignmentScheduleRequests/filterByCurrentUser(on='approver')";

    private static StubHttpClient EmptyGraph()
    {
        var http = new StubHttpClient();
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "roleEligibilitySchedules/filterByCurrentUser", """{"value":[]}""");
        http.On("GET", "roleAssignmentScheduleInstances", """{"value":[]}""");
        http.On("GET", "roleAssignmentScheduleRequests", """{"value":[]}""");
        http.On("GET", "management.azure.com", """{"value":[]}""");
        http.On("GET", "privilegedAccess/group", """{"value":[]}""");
        http.On("GET", "privilegedAccess/appRole", """{"value":[]}""");
        return http;
    }

    private static async Task<TestModel> OnlineModelAsync(StubHttpClient http)
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity());
        return await TestModel.BootstrappedAsync(state, http: http, online: true, tokens: tokens);
    }

    private static ApprovalKey Key(string id) => new(Sample.TenantKey, RoleScopeKind.EntraDirectory, id);

    [Fact]
    public async Task RefreshReadsPendingApprovalsAndNotifiesOncePerNewRequest()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;

        model.PendingApprovalCount.Should().Be(4);
        model.ApprovalsOrdered.Select(r => r.Id).Should().Equal("areq-1", "areq-2", "areq-3", "areq-4");
        model.ApprovalTenantName(model.ApprovalsOrdered[0]).Should().Be("Contoso");
        test.Notifier.Posted.Should().HaveCount(4);
        test.Notifier.Posted[0].Title.Should().Be("Approval requested");
        test.Notifier.Posted[0].Body.Should().StartWith("Global Administrator for Ann Approver, Contoso");
        test.Settings.SeenApprovals.Should().BeEquivalentTo(new[] { Key("areq-1"), Key("areq-2"), Key("areq-3"), Key("areq-4") });
        model.CanAct(AppModel.SourceOf(Key("areq-1"))).Should().BeTrue();

        await model.RefreshAllAsync();

        test.Notifier.Posted.Should().HaveCount(4);

        // A request that is gone falls out of the seen set after a full sweep, so it notifies again if it returns.
        http.On("GET", EntraApprover, """{"value":[]}""");
        await model.RefreshAllAsync();
        model.PendingApprovalCount.Should().Be(0);
        test.Settings.SeenApprovals.Should().BeEmpty();
    }

    [Fact]
    public async Task IdsSeenByAnOlderVersionAreNotAnnouncedAgain()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, """{"value":[]}""");
        using var test = await OnlineModelAsync(http);
        test.Settings.SeenApprovalIds = new HashSet<string> { "areq-1", "areq-2" };
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));

        await test.Model.RefreshAllAsync();

        test.Notifier.Posted.Should().HaveCount(2);
        test.Settings.SeenApprovals.Should().HaveCount(4);
        // Every list was read under the new keys: the bare ids have done their job.
        test.Settings.SeenApprovalIds.Should().BeEmpty();
    }

    [Fact]
    public async Task AFailedApprovalReadKeepsThePreviousListMarkedStale()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;
        model.PendingApprovalCount.Should().Be(4);

        http.On("GET", EntraApprover, """{"error":{"code":"BadGateway","message":"down"}}""", 502);
        await model.RefreshAllAsync();

        model.PendingApprovalCount.Should().Be(4);
        model.TenantErrors.Should().BeEmpty();
        var source = AppModel.SourceOf(Key("areq-1"));
        model.CanAct(source).Should().BeFalse();
        model.StaleCaption(source).Should().StartWith("Last read");
        // Inspection stays; a decision needs fresh data and sends nothing.
        (await model.DecideAsync(model.Approval(Key("areq-1"))!, true, "")).Should().Be(DecisionOutcome.Failed);
        http.Requests.Should().NotContain(r => r.Method == "PATCH");
    }

    [Fact]
    public async Task ATimedOutApprovalReadIsMarkedStaleNotFresh()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;

        // HttpTransport reports an HTTP timeout as a network error.
        http.On("GET", EntraApprover, _ => throw new PimException(PimErrorKind.Network, "The request timed out."));
        await model.RefreshAllAsync();

        model.PendingApprovalCount.Should().Be(4);
        model.CanAct(AppModel.SourceOf(Key("areq-1"))).Should().BeFalse();
        // The rest of the read still counts.
        model.Sources.Keys.Should().Contain(s => s.List == AccessList.Mine);
    }

    [Fact]
    public async Task ApprovalsFilterWithThePanelSearchButTheCountDoesNot()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;

        model.SearchQuery = "global";

        model.ApprovalsOrdered.Select(r => r.Id).Should().Equal("areq-1");
        model.PendingApprovalCount.Should().Be(4);
        model.AccessCount(AccessView.Review).Should().Be(4);
        model.Approval(Key("areq-3")).Should().NotBeNull();

        // The account searches too.
        model.SearchQuery = Sample.Identity().Upn;
        model.ApprovalsOrdered.Should().HaveCount(4);
    }

    [Fact]
    public async Task DecideRereadsFirstAndReportsWhatHappened()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        http.On("GET", "/steps", Fixtures.Text("entra-approval-steps"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;
        var request = model.Approval(Key("areq-1"))!;
        request.CanDecide.Should().BeTrue();

        // A denial needs a reason; nothing is sent.
        (await model.DecideAsync(request, false, "   ")).Should().Be(DecisionOutcome.Failed);
        model.ApprovalErrors[request.Key].Should().Contain("needs a reason");

        // Extensions and other requests go to the portal.
        (await model.DecideAsync(model.Approval(Key("areq-2"))!, true, "")).Should().Be(DecisionOutcome.Failed);

        // The service refuses: still pending, and said so.
        http.On("PATCH", "steps/step-1", """{"error":{"code":"Bad","message":"nope"}}""", 400);
        (await model.DecideAsync(request, false, "no")).Should().Be(DecisionOutcome.Failed);
        model.ApprovalErrors[request.Key].Should().Contain("nope").And.Contain("still pending");
        model.Approval(request.Key).Should().NotBeNull();
        model.ErrorLog.Entries.Should().Contain(e => e.Message.Contains("nope", StringComparison.Ordinal));

        // Accepted: the row goes, and the outcome claims no access.
        http.On("PATCH", "steps/step-1", 204);
        (await model.DecideAsync(request, true, "  fine  ")).Should().Be(DecisionOutcome.Submitted);
        // (The follow-up read lists it again here, as it would a further approval stage.)
        model.ApprovalErrors.Should().NotContainKey(request.Key);
        model.DecisionInFlight.Should().BeEmpty();
        model.AccessOutcome.Should().Be("Approval submitted");
        var patch = http.Requests.Last(r => r.Method == "PATCH");
        System.Text.Encoding.UTF8.GetString(patch.Body ?? []).Should().Contain("\"fine\"");
    }

    [Fact]
    public async Task NothingIsSentForARequestThatIsGoneOrChanged()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        http.On("GET", "/steps", Fixtures.Text("entra-approval-steps"));
        http.On("PATCH", "steps/step-1", 204);
        using var test = await OnlineModelAsync(http);
        var model = test.Model;
        var reviewed = model.Approval(Key("areq-1"))!;

        // The request now reads differently from what the reviewer saw.
        (await model.DecideAsync(reviewed with { TargetName = "Something else" }, true, "")).Should().Be(DecisionOutcome.Changed);
        model.ApprovalErrors[reviewed.Key].Should().Be(AppModel.RequestChanged);

        // Someone else decided first.
        http.On("GET", EntraApprover, """{"value":[]}""");
        (await model.DecideAsync(reviewed, true, "")).Should().Be(DecisionOutcome.NoLongerPending);
        model.AccessOutcome.Should().Be(AppModel.NoLongerPending);
        http.Requests.Should().NotContain(r => r.Method == "PATCH");
    }

    [Fact]
    public async Task ASecondSubmissionWhileOneIsInFlightIsRefused()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;
        var request = model.Approval(Key("areq-1"))!;
        model.DecisionInFlight.Add(request.Key);

        (await model.DecideAsync(request, true, "")).Should().Be(DecisionOutcome.Failed);

        model.ApprovalErrors[request.Key].Should().Contain("already being sent");
        http.Requests.Should().NotContain(r => r.Method == "PATCH");
    }

    [Fact]
    public async Task DecideRefusesAnUnknownAccountOrKind()
    {
        using var test = await TestModel.BootstrappedAsync();
        var request = new ApprovalRequest("r", new TenantKey("ghost", "t"), RoleScopeKind.EntraDirectory, ApprovalAction.Activate, "Reader", "Ann");
        (await test.Model.DecideAsync(request, true, "x")).Should().Be(DecisionOutcome.Failed);
        // Nothing to show it on: the window says the account is gone; no stray entry is left.
        test.Model.ApprovalErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task RemovingTheTenantOrAccountDropsItsApprovals()
    {
        var http = EmptyGraph();
        http.On("GET", EntraApprover, Fixtures.Text("entra-approver-requests"));
        using var test = await OnlineModelAsync(http);
        var model = test.Model;
        model.ApprovalErrors[Key("areq-1")] = "old";

        model.RemoveTenant(Sample.TenantKey);

        model.PendingApprovalCount.Should().Be(0);
        model.ApprovalErrors.Should().BeEmpty();
        model.Sources.Should().BeEmpty();
    }

    [Fact]
    public async Task AReviewRoutesToToReviewAndThePanelComesBackToAnOpenRequest()
    {
        using var test = await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] });
        var model = test.Model;

        model.OpenReview(Key("areq-1"));
        model.AccessView.Should().Be(AccessView.Review);
        model.AccessScope.Should().Be(Sample.TenantKey);

        model.SearchQuery = "ann";
        model.OpenRequestReview(Key("areq-1"));
        model.RequestDecision = false;
        model.RequestDraft.DenyReason = "not now";
        model.PanelContent.Should().Be(new PanelContent.ReviewRequest(Key("areq-1")));

        // The flyout closes when it loses focus: the page and its draft are still there.
        model.PanelOpened();
        model.PanelContent.Should().Be(new PanelContent.ReviewRequest(Key("areq-1")));
        model.RequestDecision.Should().BeFalse();
        model.RequestDraft.DenyReason.Should().Be("not now");
        model.SearchQuery.Should().Be("ann");

        // Escape steps back from the decision, then to the list, at the request that was open.
        model.HandleEscape().Should().BeTrue();
        model.RequestDecision.Should().BeNull();
        model.PanelContent.Should().Be(new PanelContent.ReviewRequest(Key("areq-1")));
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().BeOfType<PanelContent.Home>();
        model.AccessView.Should().Be(AccessView.Review);
        model.LastReviewed.Should().Be(Key("areq-1"));
        model.RequestDraft.DenyReason.Should().BeEmpty();

        // Any other opening starts on Active, for every tenant, unfiltered.
        model.PanelOpened();
        model.AccessView.Should().Be(AccessView.Active);
        model.AccessScope.Should().BeNull();
        model.SearchQuery.Should().BeEmpty();
    }

    [Fact]
    public async Task LeavingToReviewClosesTheRequestPage()
    {
        using var test = await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] });
        var model = test.Model;
        model.OpenReview(Key("areq-1"));
        model.OpenRequestReview(Key("areq-1"));
        model.AccessView = AccessView.Active;
        model.PanelContent.Should().NotBe(new PanelContent.ReviewRequest(Key("areq-1")));
        model.Select(new PanelSelection.AllTenants());
        model.ReviewingRequest.Should().BeNull();
    }
}

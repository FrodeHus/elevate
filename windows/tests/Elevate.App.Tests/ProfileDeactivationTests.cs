using System.Text.Json;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

public class ProfileDeactivationTests
{
    private static ActiveAssignment Assignment(string role = "role-def", string schedule = "s1") => new(
        Sample.Key(new EntraDirectoryScope(role, "/")), "instance-" + schedule,
        DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddHours(1), AssignmentStatus.Active, schedule);

    private static string Instances(params ActiveAssignment[] assignments) => JsonSerializer.Serialize(new
    {
        value = assignments.Select(a => new
        {
            id = a.AssignmentId,
            roleDefinitionId = ((EntraDirectoryScope)a.RoleKey.Scope).RoleDefinitionId,
            directoryScopeId = "/", roleAssignmentScheduleId = a.ScheduleId,
            assignmentType = "Activated", startDateTime = a.StartDateTime, endDateTime = a.EndDateTime,
        }),
    });

    private static async Task<TestModel> ModelAsync(params ActiveAssignment[] assignments)
    {
        var http = new StubHttpClient();
        http.On("GET", "", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "roleAssignmentScheduleInstances", Instances(assignments));
        http.On("POST", "roleAssignmentScheduleRequests", """{"id":"done","status":"Provisioned"}""", 201);
        return await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] }, http, online: true);
    }

    [Fact]
    public async Task APassTargetsOnlyCheckedReadyEntriesAndLeavesSharedOnesUnchecked()
    {
        var contributor = Assignment("contributor", "c1");
        var secAdmin = Assignment("sec-admin", "s1");
        var owner = Assignment("owner", "o1");
        using var test = await ModelAsync(contributor, secAdmin, owner);
        var model = test.Model;
        var profile = model.SaveProfile("Incident response", [contributor.RoleKey, secAdmin.RoleKey, owner.RoleKey])!;
        model.SaveProfile("SOC baseline", [secAdmin.RoleKey]);
        // Owner was already active when the run started, so the run never recorded it.
        var run = new ProfileRun(Guid.NewGuid(), profile.Id, profile.Name, DateTimeOffset.UtcNow,
            [new(contributor, "Contributor"), new(secAdmin, "Security Administrator")]);
        model.State.ProfileRuns.Add(run);
        foreach (var a in (ActiveAssignment[])[contributor, secAdmin, owner]) model.Active.Upsert(a);

        var shared = model.ProfileRunSharedEntries(run);
        shared.Should().BeEquivalentTo([secAdmin.RoleKey]);
        model.SharedProfileNames(secAdmin.RoleKey, profile.Id).Should().Equal("SOC baseline");
        model.ProfileRunTargets(run, shared).Should().BeEquivalentTo([contributor.RoleKey]);
        // Editing today's profile does not change what the run owns.
        model.UpdateProfile(profile.Id, [owner.RoleKey]);
        model.ProfileRunTargets(run, shared).Should().BeEquivalentTo([contributor.RoleKey]);

        // A sibling instance of the same role does not hide the run's own one.
        model.Active.Upsert(contributor with { AssignmentId = "later", ScheduleId = "c2", StartDateTime = DateTimeOffset.UtcNow.AddMinutes(-7), EndDateTime = DateTimeOffset.UtcNow.AddHours(4) });
        model.ProfileRunTargets(run, shared).Should().BeEquivalentTo([contributor.RoleKey]);

        // A later activation that replaced it is not this run's assignment, and is not counted.
        model.Active.Replace(contributor.RoleKey, [contributor with { AssignmentId = "later", ScheduleId = "c2", StartDateTime = DateTimeOffset.UtcNow.AddMinutes(-7) }]);
        model.DeactivationRefusal(contributor).Should().Be("Assignment replaced");
        model.ProfileRunTargets(run, shared).Should().BeEmpty();
        model.ProfileRunTargets(run, new HashSet<RoleKey>()).Should().BeEquivalentTo([secAdmin.RoleKey]);
    }

    [Fact]
    public async Task ReplacedRunEntryIsTerminalWithoutSuccessOrWrite()
    {
        var original = Assignment();
        using var test = await ModelAsync(original with { ScheduleId = "replacement", AssignmentId = "replacement" });
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow, [new(original, "Old")]);
        test.Model.State.ProfileRuns.Add(run);
        var result = await test.Model.DeactivateProfileRunAsync(run.Id);
        result[original.RoleKey].Should().Contain("skipped");
        run.Entries[0].Completed.Should().BeTrue();
        (await test.Model.DeactivateProfileRunAsync(run.Id)).Should().BeEmpty();
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
        test.Model.DeactivationPhases.Should().BeEmpty();
    }

    /// <summary>Two live instances and neither is the run's: blocked, not handled, and nothing is written.</summary>
    [Fact]
    public async Task ARunEntryAmongSeveralUnmatchedInstancesIsBlockedNotSkipped()
    {
        var original = Assignment();
        var first = original with { ScheduleId = "r1", AssignmentId = "r1" };
        var second = original with { ScheduleId = "r2", AssignmentId = "r2", StartDateTime = DateTimeOffset.UtcNow.AddMinutes(-8) };
        using var test = await ModelAsync(first, second);
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow, [new(original, "Old")]);
        test.Model.State.ProfileRuns.Add(run);
        test.Model.Active.Upsert(first);
        test.Model.Active.Upsert(second);
        test.Model.DeactivationRefusal(original).Should().Be(AppModel.ReplacedOrAmbiguous);

        var result = await test.Model.DeactivateProfileRunAsync(run.Id);
        result[original.RoleKey].Should().Be(AppModel.ReplacedOrAmbiguous);
        run.Entries[0].Completed.Should().BeFalse();
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }

    [Fact]
    public async Task ExtendingARoleWithTwoAssignmentsEndsNeither()
    {
        var soon = DateTimeOffset.UtcNow.AddMinutes(5);
        var a = Assignment() with { EndDateTime = soon };
        using var test = await ModelAsync(a, Assignment(schedule: "s2") with { EndDateTime = soon });
        var model = test.Model;
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.Active.Instances(a.RoleKey).Should().HaveCount(2);

        model.CanExtendNow(a.RoleKey, DateTimeOffset.UtcNow).Should().BeFalse(because: "Extend cannot say which assignment it means");
        await model.ExtendAsync(new ActivationRequest(a.RoleKey, TimeSpan.FromHours(1), "again"), a.Id);

        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
        model.Active.Instances(a.RoleKey).Should().HaveCount(2);
        model.Progress[a.RoleKey].Should().BeOfType<ActivationResult.Failed>();
    }

    [Fact]
    public async Task ARowDeactivateIsWithheldWhenTheReReadShowsASiblingItCannotBeToldFrom()
    {
        var target = Assignment() with { ScheduleId = null };
        using var test = await ModelAsync(target, Assignment(schedule: "s2"));

        var result = await test.Model.DeactivateAssignmentAsync(target);

        result.Should().Be(AppModel.AmbiguousDeactivation);
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }

    /// <summary>Port of the macOS deactivatingOneInstanceNamesItAndLeavesItsSibling.</summary>
    [Fact]
    public async Task DeactivatingTheDirectInstanceLeavesTheGroupOne()
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        object Instance(string id, string schedule, string memberType, int minutes) => new
        {
            id, roleAssignmentScheduleId = schedule, roleDefinitionId = "role-def", directoryScopeId = "/",
            assignmentType = "Activated", memberType, startDateTime = start, endDateTime = DateTimeOffset.UtcNow.AddMinutes(minutes),
        };
        var http = new StubHttpClient();
        http.On("GET", "", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "roleAssignmentScheduleInstances", JsonSerializer.Serialize(new
        {
            value = new[] { Instance("i-direct", "s-direct", "Direct", 42), Instance("i-ops", "s-ops", "Group", 18) },
        }));
        http.On("POST", "roleAssignmentScheduleRequests", """{"id":"done","status":"Provisioned"}""", 201);
        using var test = await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] }, http, online: true);
        var model = test.Model;
        var key = Sample.Key(new EntraDirectoryScope("role-def", "/"));
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.Active.Instances(key).Select(a => a.Source).Should().BeEquivalentTo([AssignmentSource.Direct, new AssignmentSource(true)]);

        var direct = model.Active.Instances(key).Single(a => a.ScheduleId == "s-direct");
        await model.DeactivateAsync(direct.Id);

        var posts = http.Requests.Where(r => r.Method == "POST").Select(r => System.Text.Encoding.UTF8.GetString(r.Body ?? [])).ToList();
        posts.Should().ContainSingle().Which.Should().Contain("s-direct").And.NotContain("s-ops");
        model.Active.Instances(key).Select(a => a.ScheduleId).Should().Equal("s-ops");
        // A read that still lists the ended instance brings back neither it nor a copy of the sibling.
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.Active.Instances(key).Select(a => a.ScheduleId).Should().Equal("s-ops");
    }

    [Fact]
    public async Task ADeactivatedRoleStaysGoneWhileTheServiceStillListsIt()
    {
        var original = Assignment();
        using var test = await ModelAsync(original);
        var model = test.Model;
        model.Active[original.RoleKey] = original;

        await model.DeactivateAsync(original.RoleKey);
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.Active.Should().NotContainKey(original.RoleKey);

        // Past the window the service is believed again.
        model.Deactivated[original.RoleKey] = (original, DateTimeOffset.UtcNow.AddMinutes(-6));
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.Active.Should().ContainKey(original.RoleKey);
    }

    [Fact]
    public async Task PendingRunCannotDeactivateAnUnverifiableInterval()
    {
        var active = Assignment();
        var pending = active with { Status = AssignmentStatus.PendingApproval, EndDateTime = null };
        using var test = await ModelAsync(active);
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow, [new(pending, "Pending")]);
        test.Model.State.ProfileRuns.Add(run);
        (await test.Model.DeactivateProfileRunAsync(run.Id))[active.RoleKey].Should().Contain("interval could not be verified");
        run.Entries[0].Completed.Should().BeFalse();
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }

    [Fact]
    public async Task PreflightFailureDoesNotAbortOtherProviderGroups()
    {
        using var test = await ModelAsync();
        test.Model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Reader"), Sample.Role(Sample.GroupKey, "Group")];
        test.Http.On("GET", "roleAssignmentScheduleInstances", """{"error":{"code":"Forbidden","message":"Denied"}}""", 403);
        test.Http.On("GET", "privilegedAccess/group/eligibilityScheduleInstances", """{"value":[{"id":"elig","principalId":"principal-1","groupId":"group-1","accessId":"member"}]}""");
        test.Http.On("POST", "privilegedAccess/group/assignmentScheduleRequests", Fixtures.Text("group-activate-response"), 201);
        var profile = test.Model.SaveProfile("Ops", [Sample.EntraKey, Sample.GroupKey])!;
        var outcomes = await test.Model.RunProfileAsync(profile.Id, test.Model.Plan(profile.Id), "reason", null);
        outcomes.Should().HaveCount(2);
        outcomes.Single(o => o.RoleKey == Sample.EntraKey).Result.Should().BeOfType<Elevate.Core.Coordination.ActivationResult.Failed>();
        outcomes.Single(o => o.RoleKey == Sample.GroupKey).Result.Should().BeOfType<Elevate.Core.Coordination.ActivationResult.Activated>();
        test.Model.State.ProfileRuns.Should().ContainSingle().Which.Entries.Should().ContainSingle();
    }

    [Fact]
    public async Task FreshReplacementIsSkippedEvenWhenCacheStillContainsOriginal()
    {
        var original = Assignment();
        var replacement = original with { AssignmentId = "replacement", ScheduleId = "s2" };
        using var test = await ModelAsync(replacement);
        test.Model.Active[original.RoleKey] = original;
        (await test.Model.DeactivateAssignmentAsync(original)).Should().Contain("No matching");
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
        test.Model.Active[original.RoleKey].Should().Be(replacement);
        test.Model.DeactivationPhases.Should().BeEmpty();
    }

    [Fact]
    public async Task RestrictedRunDeactivatesOnlyChosenRolesAndLeavesOthersRetryable()
    {
        var first = Assignment();
        var second = Assignment("other-role", "s2");
        using var test = await ModelAsync(first, second);
        var model = test.Model;
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow,
            [new(first, "First"), new(second, "Second")]);
        model.State.ProfileRuns.Add(run);
        var results = await model.DeactivateProfileRunAsync(run.Id, only: new HashSet<RoleKey> { first.RoleKey });
        results.Keys.Should().ContainSingle().Which.Should().Be(first.RoleKey);
        results[first.RoleKey].Should().BeNull();
        run.Entries.Select(e => e.Completed).Should().Equal(true, false);
        test.Http.Requests.Count(r => r.Method == "POST").Should().Be(1);
        // The omitted role stays available to a later, unrestricted pass.
        model.ProfileRuns(run.ProfileId).Should().ContainSingle();
    }

    [Fact]
    public async Task MixedRunRetriesOnlyFailuresAndPersistsSuccessBeforeReturning()
    {
        var first = Assignment();
        var second = Assignment("other-role", "s2");
        using var test = await ModelAsync(first, second);
        var model = test.Model;
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow,
            [new(first, "First"), new(second, "Second")]);
        model.State.ProfileRuns.Add(run);
        test.Http.On("POST", "roleAssignmentScheduleRequests", request =>
        {
            var body = System.Text.Encoding.UTF8.GetString(request.Body!);
            var response = body.Contains("other-role", StringComparison.Ordinal)
                ? """{"id":"waiting","status":"PendingApproval"}""" : """{"id":"done","status":"Provisioned"}""";
            return new Elevate.Core.Networking.HttpResponseData(201, new Dictionary<string, string>(), System.Text.Encoding.UTF8.GetBytes(response));
        });
        var results = await model.DeactivateProfileRunAsync(run.Id);
        results[first.RoleKey].Should().BeNull();
        results[second.RoleKey].Should().Contain("not completed");
        await model.SavesSettledAsync();
        test.Store.Load().ProfileRuns[0].Entries.Select(e => e.Completed).Should().Equal(true, false);
        test.Http.On("POST", "roleAssignmentScheduleRequests", """{"id":"done","status":"Provisioned"}""", 201);
        var retry = await model.DeactivateProfileRunAsync(run.Id);
        retry.Keys.Should().ContainSingle().Which.Should().Be(second.RoleKey);
        test.Http.Requests.Count(r => r.Method == "POST").Should().Be(3);
        model.State.ProfileRuns[0].Entries.Should().OnlyContain(e => e.Completed);
    }

    [Fact]
    public async Task MinimumPeriodAndPendingRunsRemainRetryableWithoutPosting()
    {
        var young = Assignment() with { StartDateTime = DateTimeOffset.UtcNow.AddMinutes(-1) };
        using var test = await ModelAsync(young);
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow,
            [new(young, "Young"), new(Assignment("pending", "pending") with { Status = AssignmentStatus.PendingApproval }, "Pending")]);
        test.Model.State.ProfileRuns.Add(run);
        var results = await test.Model.DeactivateProfileRunAsync(run.Id);
        results[young.RoleKey].Should().Contain("5-minute minimum");
        run.Entries.Should().OnlyContain(e => !e.Completed);
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }

    [Fact]
    public async Task ExpiredScheduledRunIsTerminalWithoutPosting()
    {
        var expired = Assignment() with
        {
            Status = AssignmentStatus.Scheduled,
            StartDateTime = DateTimeOffset.UtcNow.AddHours(-2),
            EndDateTime = DateTimeOffset.UtcNow.AddHours(-1),
        };
        using var test = await ModelAsync();
        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow,
            [new(expired, "Expired schedule")]);
        test.Model.State.ProfileRuns.Add(run);

        var result = await test.Model.DeactivateProfileRunAsync(run.Id);

        result[expired.RoleKey].Should().Contain("Expired");
        run.Entries[0].Completed.Should().BeTrue();
        (await test.Model.DeactivateProfileRunAsync(run.Id)).Should().BeEmpty();
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }

    [Fact]
    public async Task PreviewBlocksUnverifiableAndUnconfirmedEntriesAndDisablesAnAllBlockedPass()
    {
        var active = Assignment();
        var pending = active with { Status = AssignmentStatus.PendingApproval, EndDateTime = null };
        using var test = await ModelAsync(active);
        var model = test.Model;
        model.Active[active.RoleKey] = active;
        model.DeactivationDisposition(pending).Should()
            .Be(ProfileRun.Disposition.Blocked("Original activation interval could not be verified; deactivate this role individually"));
        model.DeactivationRefusal(pending).Should().Be("Original activation interval could not be verified; deactivate this role individually");
        model.CanDeactivateAny([pending]).Should().BeFalse();

        var waiting = Assignment("other-role", "s2");
        model.Active[waiting.RoleKey] = waiting with { Status = AssignmentStatus.PendingProvisioning };
        model.DeactivationRefusal(waiting).Should().Be("Awaiting active assignment confirmation");
        model.Active.Remove(waiting.RoleKey);
        model.DeactivationRefusal(waiting).Should().Be("Already inactive or expired");
        // A skipped entry still completes on a pass, so it keeps the button live; blocked ones alone do not.
        model.CanDeactivateAny([pending, waiting]).Should().BeTrue();
        model.CanDeactivateAny([pending]).Should().BeFalse();

        model.DeactivationRefusal(active).Should().BeNull();
        model.DeactivationDisposition(active).Should().Be(ProfileRun.Disposition.Ready);
        model.CanDeactivateAny([pending, active]).Should().BeTrue();
        model.CanDeactivateAny([]).Should().BeFalse();
    }

    [Fact]
    public async Task PreviewLayersAppStateOverTheAssignmentDisposition()
    {
        var active = Assignment();
        using var test = await ModelAsync(active);
        var model = test.Model;
        model.Active[active.RoleKey] = active;
        model.InFlight.Add(active.RoleKey);
        model.DeactivationRefusal(active).Should().Be("Operation in progress");
        model.CanDeactivateAny([active]).Should().BeFalse();
        model.InFlight.Remove(active.RoleKey);

        var run = new ProfileRun(Guid.NewGuid(), Guid.NewGuid(), "Ops", DateTimeOffset.UtcNow, [new(active, "Reader", Completed: true)]);
        model.State.ProfileRuns.Add(run);
        model.DeactivationDisposition(active).Should().Be(ProfileRun.Disposition.Completed);
        model.DeactivationRefusal(active).Should().Be("Already handled · skipped");
        model.CanDeactivateAny([active]).Should().BeFalse();
        model.State.ProfileRuns.Clear();

        var foreign = active with { RoleKey = active.RoleKey with { IdentityId = "someone-else" } };
        model.Active[foreign.RoleKey] = foreign;
        model.DeactivationRefusal(foreign).Should().Be("Account unavailable");
        model.CanDeactivateAny([foreign]).Should().BeFalse();
    }

    [Fact]
    public async Task FreshPreexistingAssignmentIsSkippedByProfileActivation()
    {
        var assignment = Assignment();
        using var test = await ModelAsync(assignment);
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(assignment.RoleKey, "Reader")];
        model.Active.Clear();
        var profile = model.SaveProfile("Ops", [assignment.RoleKey])!;
        var plan = model.Plan(profile.Id);
        (await model.RunProfileAsync(profile.Id, plan, "reason", null)).Should().BeEmpty();
        test.Http.Requests.Where(r => r.Method == "POST").Should().BeEmpty();
    }
}

public class DeactivationStateClearingTests
{
    [Fact]
    public async Task ForgettingAnIdentityDropsItsDeactivationErrorsAndPhases()
    {
        using var test = await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] }, online: true);
        var model = test.Model;
        var other = new RoleKey("id-2", Sample.TenantId, new EntraDirectoryScope("role-def", "/"));
        model.DeactivationErrors[Sample.EntraKey] = "Denied";
        model.DeactivationErrors[other] = "Kept";
        model.DeactivationPhases[Sample.EntraKey] = ActivationIconPhase.Working;
        model.DeactivationPhases[other] = ActivationIconPhase.Working;

        model.ForgetIdentity(Sample.IdentityId);

        model.DeactivationErrors.Keys.Should().Equal(other);
        model.DeactivationPhases.Keys.Should().Equal(other);
    }
}

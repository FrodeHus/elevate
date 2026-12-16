using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelProfileTests
{
    private static async Task<TestModel> ModelAsync(StubHttpClient? http = null)
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var test = await TestModel.BootstrappedAsync(state, http: http);
        test.Http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        test.Http.On("GET", "roleAssignments", """{"value":[]}""");
        test.Model.Roles[Sample.TenantKey] =
        [
            Sample.Role(Sample.EntraKey, "Global Reader"),
            Sample.Role(Sample.AzureKey, "Owner"),
            Sample.Role(Sample.GroupKey, "Platform Admins"),
        ];
        return test;
    }

    [Fact]
    public async Task AnEndedActivationStillInTheActiveListDoesNotBlockTheRun()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        using var test = await ModelAsync(http);
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;
        // Ended 30 s ago: inside the grace period the lapse sweep leaves it in Active.
        model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey, DateTimeOffset.UtcNow.AddSeconds(-30));
        var plan = model.Plan(profile.Id);
        plan.Select(i => i.Disposition).Should().Equal(ProfilePlanDisposition.Activate);
        (await model.RunProfileAsync(profile.Id, plan, "reason", null)).Should().HaveCount(1);
        test.Http.Requests.Where(r => r.Method != "GET").Should().HaveCount(1);
    }

    /// <summary>A failed request is not access: the run asks again instead of skipping the role.</summary>
    [Fact]
    public async Task ACachedFailureIsRequestedAgainByTheRun()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        using var test = await ModelAsync(http);
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;
        model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey) with { Status = AssignmentStatus.Failed("boom") };
        var plan = model.Plan(profile.Id);
        plan.Select(i => i.Disposition).Should().Equal(ProfilePlanDisposition.Activate);
        (await model.RunProfileAsync(profile.Id, plan, "reason", null)).Should().HaveCount(1);
        test.Http.Requests.Where(r => r.Method != "GET").Should().HaveCount(1);
    }

    /// <summary>A role checked earlier that can no longer be activated is not saved into a profile.</summary>
    [Fact]
    public async Task SavingASelectionRefusesARoleThatCanNoLongerBeActivated()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var gone = Sample.Key(new EntraDirectoryScope("gone", "/"));
        model.SaveSelectedProfile("Ops", [Sample.EntraKey, gone]).Should().Contain("can no longer be activated");
        model.State.Profiles.Should().BeEmpty();
    }

    /// <summary>A starred role also pinned as a named one-role profile is one star in Quick access; the profile stays in Manage profiles.</summary>
    [Fact]
    public async Task ARoleStarredAndPinnedUnderAnotherNameShowsOnce()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        model.SetFavorite(Sample.EntraKey, "Global Reader", true).Should().BeTrue();
        model.SaveSelectedProfile("Reader shortcut", [Sample.EntraKey], pin: true).Should().BeNull();
        model.SidebarFavorites.Should().ContainSingle().Which.Name.Should().Be("Global Reader");
        model.State.Profiles.Should().HaveCount(2);
    }

    [Fact]
    public async Task StalePlanNeverExtendsAnAssignmentCreatedAfterPlanning()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;
        var plan = model.Plan(profile.Id);
        var existing = Sample.Assignment(Sample.EntraKey);
        model.Active[Sample.EntraKey] = existing;
        (await model.RunProfileAsync(profile.Id, plan, "reason", null)).Should().BeEmpty();
        model.Active[Sample.EntraKey].Should().Be(existing);
        test.Http.Requests.Where(r => r.Method != "GET").Should().BeEmpty();
        model.State.ProfileRuns.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivationChecksEachExactAssignmentAndItsMinimumPeriod()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var now = DateTimeOffset.UtcNow;
        var original = Sample.Assignment(Sample.EntraKey) with { StartDateTime = now.AddMinutes(-2) };
        model.Active[Sample.EntraKey] = original;
        model.DeactivationRefusal(original, now).Should().Be("Can be deactivated in 180 s (minimum activation period)");
        // A refresh replaces what it read; a row with another id is otherwise a sibling instance.
        model.Active.Replace(Sample.EntraKey, [original with { AssignmentId = "replacement" }]);
        model.DeactivationRefusal(original).Should().Be("Assignment replaced");
        (await model.DeactivateAssignmentAsync(original)).Should().Be("Offline");
        test.Http.Requests.Where(r => r.Method != "GET").Should().BeEmpty();
        model.Active[Sample.EntraKey].AssignmentId.Should().Be("replacement");
    }

    [Fact]
    public async Task RunHistorySurvivesProfileEditsAndSeparatesExecutions()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        using var test = await ModelAsync(http);
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;
        await model.RunProfileAsync(profile.Id, model.Plan(profile.Id), "reason", null);
        model.State.ProfileRuns.Should().ContainSingle().Which.Entries.Should().ContainSingle();
        model.Active.Clear();
        await model.RunProfileAsync(profile.Id, model.Plan(profile.Id), "reason", null);
        model.State.ProfileRuns.Should().HaveCount(2);
        model.RenameProfile(profile.Id, "Renamed");
        model.DeleteProfile(profile.Id);
        model.State.ProfileRuns.Select(r => r.ProfileName).Should().Equal("Ops", "Ops");
        await model.SavesSettledAsync();
        test.Store.Load().ProfileRuns.Should().HaveCount(2);
    }

    [Fact]
    public async Task FavoriteIsAPinnedOneRoleProfileAndStopsAtThePinLimit()
    {
        using var test = await ModelAsync();
        var model = test.Model;

        model.SetFavorite(Sample.EntraKey, "Reader", true).Should().BeTrue();
        model.IsFavorite(Sample.EntraKey).Should().BeTrue();
        model.PinnedProfiles.Should().ContainSingle(p => p.Name == "Reader" && p.Entries.Single().RoleKey == Sample.EntraKey);

        // Un-starring removes the profile the star made; favoriting again leaves one, not two.
        model.SetFavorite(Sample.EntraKey, "Reader", false).Should().BeTrue();
        model.IsFavorite(Sample.EntraKey).Should().BeFalse();
        model.SetFavorite(Sample.EntraKey, "Reader", true).Should().BeTrue();
        model.Profiles.Should().ContainSingle();

        for (var i = 1; i < ProfilePins.Limit; i++)
        {
            model.SetPinned(model.SaveProfile($"P{i}", [Sample.EntraKey, Sample.AzureKey])!.Id, true).Should().BeTrue();
        }

        model.SetFavorite(Sample.GroupKey, "Group", true).Should().BeFalse();
        model.Notice.Should().Contain($"The sidebar holds {ProfilePins.Limit} favorites and pinned profiles in total. Remove one to add ");
        model.Profiles.Should().HaveCount(ProfilePins.Limit);
    }

    [Fact]
    public async Task SaveProfileOrdersEntriesAndRemembersDurations()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        model.State.Remember(Sample.GroupKey, "x", TimeSpan.FromMinutes(30));

        var profile = model.SaveProfile("  Ops  ", [Sample.GroupKey, Sample.AzureKey, Sample.EntraKey])!;

        profile.Name.Should().Be("Ops");
        // Same account and tenant: ordered by kind (Entra, Azure, Group).
        profile.Entries.Select(e => e.RoleKey).Should().Equal(Sample.EntraKey, Sample.AzureKey, Sample.GroupKey);
        profile.Entries[2].LastDuration.Should().Be(TimeSpan.FromMinutes(30));
        profile.Entries[0].LastDuration.Should().BeNull();
        model.Profiles.Should().ContainSingle(p => p.Id == profile.Id);
        model.SaveProfile("   ", [Sample.EntraKey])!.Name.Should().Be("Untitled profile");
    }

    [Fact]
    public async Task UpdateProfileKeepsRememberedDurationsOfSurvivingEntries()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey, Sample.AzureKey])!;
        profile.Entries[0] = profile.Entries[0] with { LastDuration = TimeSpan.FromHours(2) };
        model.State.UpsertProfile(profile);

        model.UpdateProfile(profile.Id, [Sample.EntraKey, Sample.GroupKey]);

        var updated = model.Profile(profile.Id)!;
        updated.Entries.Select(e => e.RoleKey).Should().Equal(Sample.EntraKey, Sample.GroupKey);
        updated.Entries[0].LastDuration.Should().Be(TimeSpan.FromHours(2));
    }

    [Fact]
    public async Task RenameDeleteAndMove()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var a = model.SaveProfile("A", [Sample.EntraKey])!;
        var b = model.SaveProfile("B", [Sample.AzureKey])!;

        model.RenameProfile(a.Id, "  ").Should().NotBeNull();
        model.Profile(a.Id)!.Name.Should().Be("A");
        model.RenameProfile(a.Id, " Alpha ").Should().BeNull();
        model.Profile(a.Id)!.Name.Should().Be("Alpha");

        // The keyboard's reorder moves one step and stops at the ends.
        model.MoveProfile(a.Id, up: true);
        model.Profiles.Select(p => p.Id).Should().Equal(a.Id, b.Id);
        model.MoveProfile(a.Id, up: false);
        model.Profiles.Select(p => p.Id).Should().Equal(b.Id, a.Id);
        model.MoveProfile(a.Id, up: false);
        model.Profiles.Select(p => p.Id).Should().Equal(b.Id, a.Id);
        model.MoveProfile(a.Id, up: true);

        model.MoveProfiles([1], 0);
        model.Profiles.Select(p => p.Id).Should().Equal(b.Id, a.Id);

        test.Settings.HotKey = new HotKeyBinding(HotKeyBinding.ModControl, 0x45, "Ctrl+E");
        test.Settings.HotKeyProfileId = a.Id;
        model.ApplyHotKey();
        test.HotKeys.Registered.Should().NotBeNull();
        model.SetPinned(a.Id, true).Should().BeTrue();
        var message = model.ProfileDeleteMessage(model.Profile(a.Id)!);
        message.Should().Contain("Quick access").And.Contain("global shortcut").And.EndWith("Current access is not changed.");
        model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey);

        model.DeleteProfile(a.Id);

        // Nothing is deactivated, and the shortcut is not handed to another profile.
        model.Active.ContainsKey(Sample.EntraKey).Should().BeTrue();

        model.Profiles.Select(p => p.Id).Should().Equal(b.Id);
        test.Settings.HotKeyProfileId.Should().BeNull();
        test.HotKeys.Registered.Should().BeNull();
    }

    [Fact]
    public async Task SavingKeepsEveryTargetTheChosenDurationsAndChangesNoAccess()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var active = Sample.Assignment(Sample.AzureKey, DateTimeOffset.UtcNow.AddMinutes(42));
        model.Active[Sample.AzureKey] = active;
        model.SelectMode = true;
        RoleKey[] keys = [Sample.EntraKey, Sample.AzureKey, Sample.GroupKey];

        // One duration is changed in the form, one asks for more than the policy allows.
        model.SaveSelectedProfile("Incident response", keys, new Dictionary<RoleKey, TimeSpan>
        {
            [Sample.EntraKey] = TimeSpan.FromHours(2),
            [Sample.GroupKey] = TimeSpan.FromHours(24),
        }, pin: true).Should().BeNull();

        var saved = model.Profiles.Single();
        saved.Entries.Select(e => e.RoleKey).Should().BeEquivalentTo(keys);
        saved.Pinned.Should().BeTrue();
        saved.Entries.Single(e => e.RoleKey == Sample.EntraKey).LastDuration.Should().Be(TimeSpan.FromHours(2));
        saved.Entries.Single(e => e.RoleKey == Sample.GroupKey).LastDuration.Should().Be(RolePolicy.ManualDefault.MaximumDuration);
        // Untouched: nothing stored, so the run resolves memory, then the policy, never time remaining.
        saved.Entries.Single(e => e.RoleKey == Sample.AzureKey).LastDuration.Should().BeNull();
        model.Active[Sample.AzureKey].Should().Be(active);
        model.State.ProfileRuns.Should().BeEmpty();
        test.Http.Requests.Where(r => r.Method != "GET").Should().BeEmpty();
        model.SelectMode.Should().BeFalse();
    }

    [Fact]
    public async Task APinThatDoesNotFitLeavesTheProfileSavedAndSaysSo()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        for (var i = 0; i < ProfilePins.Limit; i++)
        {
            model.SetPinned(model.SaveProfile($"P{i}", [Sample.EntraKey, Sample.AzureKey])!.Id, true).Should().BeTrue();
        }

        model.SaveSelectedProfile("Extra", [Sample.GroupKey, Sample.EntraKey], pin: true).Should().BeNull();

        model.Profiles.Single(p => p.Name == "Extra").Pinned.Should().BeFalse();
        model.Notice.Should().Contain("saved but not pinned");
    }

    [Fact]
    public async Task PinningPersistsAndStopsAtTheLimit()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var profiles = Enumerable.Range(0, ProfilePins.Limit + 1).Select(i => model.SaveProfile($"P{i}", [Sample.EntraKey])!).ToList();

        foreach (var p in profiles.Take(ProfilePins.Limit))
        {
            model.SetPinned(p.Id, true).Should().BeTrue();
        }

        model.SetPinned(profiles[ProfilePins.Limit].Id, true).Should().BeFalse();
        model.PinnedProfiles.Select(p => p.Name).Should().Equal("P0", "P1", "P2", "P3");

        model.SetPinned(profiles[1].Id, false).Should().BeTrue();
        model.PinnedProfiles.Select(p => p.Name).Should().Equal("P0", "P2", "P3");
    }

    [Fact]
    public async Task EntriesAreAddedRemovedAndGivenDurationsInPlace()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;

        model.AddProfileEntries(profile.Id, [Sample.GroupKey, Sample.EntraKey]);

        // Same account and tenant: ordered by kind, and the existing key is not duplicated.
        model.Profile(profile.Id)!.Entries.Select(e => e.RoleKey).Should().Equal(Sample.EntraKey, Sample.GroupKey);

        model.SetProfileEntryDuration(profile.Id, Sample.GroupKey, TimeSpan.FromHours(2));
        model.Profile(profile.Id)!.Entries.Single(e => e.RoleKey == Sample.GroupKey).LastDuration.Should().Be(TimeSpan.FromHours(2));

        // Adding more goes after what is there: the existing order and the duration chosen stay.
        model.AddProfileEntries(profile.Id, [Sample.AzureKey]);
        var entries = model.Profile(profile.Id)!.Entries;
        entries.Select(e => e.RoleKey).Should().Equal(Sample.EntraKey, Sample.GroupKey, Sample.AzureKey);
        entries[1].LastDuration.Should().Be(TimeSpan.FromHours(2));

        model.RemoveProfileEntry(profile.Id, Sample.EntraKey);
        model.Profile(profile.Id)!.Entries.Select(e => e.RoleKey).Should().Equal(Sample.GroupKey, Sample.AzureKey);
    }

    [Fact]
    public async Task NewProfileIsEmptyAndTheShortcutBindsToOneProfile()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        // A draft needs a name before anything is stored.
        model.ProfileNameRefusal("   ").Should().NotBeNull();
        model.Profiles.Should().BeEmpty();
        model.ProfileNameRefusal("Fresh").Should().BeNull();
        var fresh = model.SaveProfile("Fresh", [])!;
        model.Profile(fresh.Id)!.Entries.Should().BeEmpty();

        model.SetHotKeyProfile(fresh.Id);
        test.Settings.HotKeyProfileId.Should().Be(fresh.Id);
        model.SetHotKeyProfile(null);
        test.Settings.HotKeyProfileId.Should().BeNull();

        model.SetHotKeyProfile(fresh.Id);
        model.DeleteProfile(fresh.Id);
        test.Settings.HotKeyProfileId.Should().BeNull();
        model.Profiles.Should().BeEmpty();
    }

    [Fact]
    public async Task PlanReportsDispositionsAndTreatsBusyTenantsAsNotLoaded()
    {
        using var test = await ModelAsync();
        var model = test.Model;
        var gone = Sample.Key(new EntraDirectoryScope("gone", "/"));
        var profile = model.SaveProfile("Ops", [Sample.EntraKey, Sample.AzureKey, gone])!;
        model.Active[Sample.AzureKey] = Sample.Assignment(Sample.AzureKey);

        // The unknown role has no display name, so it sorts first among the Entra entries.
        profile.Entries.Select(e => e.RoleKey).Should().Equal(gone, Sample.EntraKey, Sample.AzureKey);

        var items = model.Plan(profile.Id);
        items.Select(i => i.Disposition).Should().Equal(
            ProfilePlanDisposition.NotEligible, ProfilePlanDisposition.Activate, ProfilePlanDisposition.AlreadyActive);

        model.Busy.Add(Sample.TenantKey);
        model.Plan(profile.Id).Select(i => i.Disposition).Should().Equal(
            ProfilePlanDisposition.NotLoaded, ProfilePlanDisposition.Activate, ProfilePlanDisposition.AlreadyActive);
        model.Plan(Guid.NewGuid()).Should().BeEmpty();
    }

    [Fact]
    public async Task RunProfileActivatesAndRemembersReasonAndDurations()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        using var test = await ModelAsync(http);
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [Sample.EntraKey, Sample.AzureKey])!;
        model.Active[Sample.AzureKey] = Sample.Assignment(Sample.AzureKey);
        var items = model.Plan(profile.Id);
        items = [.. items.Select(i => i.RoleKey == Sample.EntraKey ? i with { Duration = TimeSpan.FromMinutes(90) } : i)];

        var outcomes = await model.RunProfileAsync(profile.Id, items, "INC-9", null);

        outcomes.Should().ContainSingle().Which.Result.Should().BeOfType<ActivationResult.Activated>();
        var saved = model.Profile(profile.Id)!;
        saved.LastJustification.Should().Be("INC-9");
        saved.Entries.Single(e => e.RoleKey == Sample.EntraKey).LastDuration.Should().Be(TimeSpan.FromMinutes(90));
        // The already-active entry keeps its planned duration too; it was not skipped as ineligible.
        saved.Entries.Single(e => e.RoleKey == Sample.AzureKey).LastDuration.Should().Be(TimeSpan.FromHours(1));
        model.Remembered(Sample.EntraKey)!.Justification.Should().Be("INC-9");
        model.RunRequests.Should().BeEmpty();
        model.RequestRun(profile.Id);
        model.RunRequests[profile.Id].Should().Be(1);
    }

    [Fact]
    public async Task QuickRunNeedsTheDialogWithoutARememberedReasonAndRunsWithOne()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true);
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Global Reader")];
        var profile = model.SaveProfile("Ops", [Sample.EntraKey])!;

        (await model.QuickRunAsync(profile.Id)).Should().BeFalse();
        (await model.QuickRunAsync(Guid.NewGuid())).Should().BeFalse();

        profile.LastJustification = "INC-1";
        model.State.UpsertProfile(profile);

        (await model.QuickRunAsync(profile.Id)).Should().BeTrue();

        model.Active.Should().ContainKey(Sample.EntraKey);
        test.Notifier.Posted.Should().ContainSingle().Which.Should().Be(("Ops", "Active for 2 h"));
    }

    [Fact]
    public async Task AShortcutRunOpensTheDialogWhenATenantWasNeverRead()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, online: true);
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Global Reader")];
        var unread = Sample.EntraKey with { TenantId = "tenant-2", Scope = new EntraDirectoryScope("other", "/") };
        var profile = model.SaveProfile("Ops", [Sample.EntraKey, unread])!;
        profile.LastJustification = "INC-1";
        model.State.UpsertProfile(profile);

        (await model.QuickRunAsync(profile.Id)).Should().BeFalse();
        model.Active.Should().BeEmpty();
    }

    [Fact]
    public async Task QuickActivateUsesTheRememberedReasonOrAsksForTheDialog()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true);
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Global Reader")];

        (await model.QuickActivateAsync(Sample.EntraKey)).Should().BeFalse();

        model.State.Remember(Sample.EntraKey, "INC-2", TimeSpan.FromHours(1));
        (await model.QuickActivateAsync(Sample.EntraKey)).Should().BeTrue();

        model.Active.Should().ContainKey(Sample.EntraKey);
        test.Notifier.Posted.Should().ContainSingle().Which.Title.Should().Be("Global Reader");
    }

    [Fact]
    public async Task QuickActivateOfflineIsHandledWithoutADialog()
    {
        using var test = await ModelAsync();
        (await test.Model.QuickActivateAsync(Sample.EntraKey)).Should().BeTrue();
        test.Notifier.Posted.Should().BeEmpty();
    }
}

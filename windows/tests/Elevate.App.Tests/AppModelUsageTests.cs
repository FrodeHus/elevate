using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Recording role usage and the two questions drawn from it: what is rarely used, what to suggest.</summary>
public class AppModelUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static RoleKey Entra(string id) => Sample.Key(new EntraDirectoryScope(id, "/"));

    private static RoleKey Azure(string id) => Sample.Key(new AzureResourceScope("/subscriptions/s1", id));

    private static StubHttpClient ActivationHttp()
    {
        var http = new StubHttpClient();
        http.On("GET", "roleAssignmentSchedule", """{"value":[]}""");
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("POST", "roleAssignmentScheduleRequests", Fixtures.Text("entra-activate-response"), 201);
        return http;
    }

    private static async Task<TestModel> SeededAsync(IEnumerable<RoleKey> keys, StubHttpClient? http = null)
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var test = await TestModel.BootstrappedAsync(state, http: http ?? ActivationHttp(), online: true);
        test.Model.UsageNow = () => Now;
        // Bootstrapping refreshed on the real clock; start the record from the test's.
        test.Model.State.RoleUsage = RoleUsageLog.Empty;
        test.Model.Roles[Sample.TenantKey] = [.. keys.Select(k => Sample.Role(k, "R-" + k.Scope switch
        {
            EntraDirectoryScope e => e.RoleDefinitionId,
            AzureResourceScope a => a.RoleDefinitionId,
            _ => "x",
        }))];
        return test;
    }

    /// <summary>Entries first seen 100 days ago, so each of <paramref name="keys"/> is unused.</summary>
    private static void Age(AppModel model, IEnumerable<RoleKey> keys) =>
        model.State.RoleUsage = model.State.RoleUsage.Observe(Sample.TenantKey, keys.ToHashSet(), Now.AddDays(-100));

    private static async Task ActivateDirectlyAsync(AppModel model, RoleKey key, int times)
    {
        for (var i = 0; i < times; i++)
        {
            // Each is an activation of its own: one that is still active would be left alone.
            model.Active.Remove(key);
            await model.ActivateAsync([new ActivationRequest(key, TimeSpan.FromHours(1), "j")]);
        }
    }

    // Recording

    [Fact]
    public async Task DiscoveryStampsFirstSeen()
    {
        using var test = await SeededAsync([]);
        await test.Model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [Sample.Role(Sample.EntraKey, "A")]);
        test.Model.State.RoleUsage.Entry(Sample.EntraKey)!.FirstSeen.Should().Be(Now);
    }

    [Fact]
    public async Task EmptyDiscoveryDropsNothingEvenWithManualRoles()
    {
        using var test = await SeededAsync([Entra("manual")]);
        await test.Model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [Sample.Role(Sample.EntraKey, "A")]);
        await test.Model.ObserveDiscoveredRolesAsync(Sample.TenantKey, []);
        test.Model.State.RoleUsage.Entry(Sample.EntraKey).Should().NotBeNull();
    }

    [Fact]
    public async Task PartialOrFailedRefreshDropsNothing()
    {
        var http = new StubHttpClient();
        http.On("GET", "https://", "{}", 500);
        using var test = await SeededAsync([Sample.EntraKey], http);
        var model = test.Model;
        await model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [Sample.Role(Sample.EntraKey, "A"), Sample.Role(Sample.GroupKey, "G")]);
        await model.RefreshAsync(Sample.TenantKey, new HashSet<RoleScopeKind> { RoleScopeKind.Group }, interactive: false);
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.State.RoleUsage.Entry(Sample.EntraKey).Should().NotBeNull();
        model.State.RoleUsage.Entry(Sample.GroupKey).Should().NotBeNull();
    }

    /// <summary>Every read succeeds; the Entra role is active.</summary>
    private static StubHttpClient ActiveEntraHttp()
    {
        var http = new StubHttpClient();
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "https://", """{"value":[]}""");
        var start = DateTimeOffset.UtcNow.AddMinutes(-10).ToString("o");
        var end = DateTimeOffset.UtcNow.AddHours(1).ToString("o");
        http.On("GET", "roleAssignmentScheduleInstances", $$"""
            {"value":[{"id":"i","roleAssignmentScheduleId":"s","roleDefinitionId":"role-def","directoryScopeId":"/",
            "assignmentType":"Activated","startDateTime":"{{start}}","endDateTime":"{{end}}"}]}
            """);
        return http;
    }

    [Fact]
    public async Task SeenActiveOnRefreshSetsLastUsed()
    {
        using var test = await SeededAsync([Sample.EntraKey], ActiveEntraHttp());
        await test.Model.RefreshAsync(Sample.TenantKey, interactive: false);
        var entry = test.Model.State.RoleUsage.Entry(Sample.EntraKey)!;
        entry.LastUsed.Should().Be(Now);
        entry.RecentDirect.Should().BeEmpty();
    }

    [Fact]
    public async Task SeenActiveIsStampedAtMostDaily()
    {
        using var test = await SeededAsync([Sample.EntraKey], ActiveEntraHttp());
        var model = test.Model;
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.UsageNow = () => Now.AddMinutes(5);
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.State.RoleUsage.Entry(Sample.EntraKey)!.LastUsed.Should().Be(Now);
        var nextDay = Now.AddDays(1).AddMinutes(1);
        model.UsageNow = () => nextDay;
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.State.RoleUsage.Entry(Sample.EntraKey)!.LastUsed.Should().Be(nextDay);
    }

    [Fact]
    public async Task ConsentBlockedOrFailedRefreshStillStampsFirstSeen()
    {
        var http = new StubHttpClient();
        http.On("GET", "https://", "{}", 500);
        using var test = await SeededAsync([Sample.EntraKey], http);
        var model = test.Model;
        var recorded = Entra("recorded");
        model.State.RoleUsage = model.State.RoleUsage.MarkUsed(recorded, direct: false, Now.AddDays(-1));

        // Every read fails: the roles already listed stay, and are stamped.
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.State.RoleUsage.Entry(Sample.EntraKey)!.FirstSeen.Should().Be(Now);
        model.State.RoleUsage.Entry(recorded).Should().NotBeNull();

        // Consent blocked: the same holds for a role that appears while it is.
        var later = Entra("later");
        model.State.Tenants[0] = model.State.Tenants[0] with { DiscoveryMode = DiscoveryMode.ManualRoles };
        model.Roles[Sample.TenantKey] = [.. model.Roles[Sample.TenantKey], Sample.Role(later, "Later")];
        model.UsageNow = () => Now.AddMinutes(1);
        await model.RefreshAsync(Sample.TenantKey, interactive: false);
        model.State.RoleUsage.Entry(later)!.FirstSeen.Should().Be(Now.AddMinutes(1));
        model.State.RoleUsage.Entry(recorded).Should().NotBeNull();
        model.State.RoleUsage.Entry(Sample.EntraKey)!.FirstSeen.Should().Be(Now);
    }

    [Fact]
    public async Task DirectActivationCountsTowardsSuggestion()
    {
        using var test = await SeededAsync([Sample.EntraKey]);
        await ActivateDirectlyAsync(test.Model, Sample.EntraKey, 3);
        test.Model.SuggestedFavorites.Select(r => r.Key).Should().Equal(Sample.EntraKey);
    }

    [Fact]
    public async Task ProfileRunDoesNot()
    {
        using var test = await SeededAsync([Sample.EntraKey]);
        for (var i = 0; i < 3; i++)
        {
            await test.Model.ActivateAsync([new ActivationRequest(Sample.EntraKey, TimeSpan.FromHours(1), "j")], profileRunId: Guid.NewGuid());
        }

        test.Model.State.RoleUsage.Entry(Sample.EntraKey)!.LastUsed.Should().Be(Now);
        test.Model.SuggestedFavorites.Should().BeEmpty();
    }

    [Fact]
    public async Task UsageFollowsRekeyedManualRole()
    {
        const string definition = "/subscriptions/sub-1/providers/Microsoft.Authorization/roleDefinitions/def-1";
        var http = new StubHttpClient();
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "roleDefinitions", $$$"""{"value":[{"id":"{{{definition}}}","name":"def-1","properties":{"roleName":"Contributor"}}]}""");
        http.On("GET", "roleEligibilityScheduleInstances", $$$"""
            {"value":[{"name":"e","id":"e","properties":{"scope":"/subscriptions/sub-1","roleDefinitionId":"{{{definition}}}",
            "principalId":"p","status":"Provisioned","roleEligibilityScheduleId":"/x/sched"}}]}
            """);
        http.On("PUT", "roleAssignmentScheduleRequests", """
            {"name":"n","id":"n","properties":{"scope":"/subscriptions/sub-1","roleDefinitionId":"%DEF%","principalId":"p",
            "status":"Provisioned","targetRoleAssignmentScheduleId":"s","scheduleInfo":{"expiration":{"type":"AfterDuration","duration":"PT1H"}}}}
            """.Replace("%DEF%", definition), 201);
        var manual = Sample.Key(new AzureResourceScope("/subscriptions/sub-1", "Contributor"));
        var answered = Sample.Key(new AzureResourceScope("/subscriptions/sub-1", definition));
        using var test = await SeededAsync([manual], http);

        await test.Model.ActivateAsync([new ActivationRequest(manual, TimeSpan.FromHours(1), "j")]);

        test.Model.State.RoleUsage.Entry(answered)!.LastUsed.Should().Be(Now);
        test.Model.State.RoleUsage.Entry(manual).Should().BeNull();
    }

    // Rarely used

    [Fact]
    public async Task RarelyUsedExcludesActiveFavouriteAndProfileMembers()
    {
        var keys = Enumerable.Range(1, 4).Select(i => Entra($"r{i}")).ToList();
        using var test = await SeededAsync(keys);
        var model = test.Model;
        Age(model, keys);
        model.Active[keys[0]] = Sample.Assignment(keys[0]);
        model.SetFavorite(keys[1], "Two", true).Should().BeTrue();
        model.SaveProfile("Ops", [keys[2]]);
        keys.Take(3).Should().OnlyContain(k => !model.IsRarelyUsed(k));
        model.IsRarelyUsed(keys[3]).Should().BeTrue();
    }

    [Fact]
    public async Task FoldNeedsThreeAndIsOffWhileSearching()
    {
        var keys = Enumerable.Range(1, 3).Select(i => Entra($"r{i}")).ToList();
        using var test = await SeededAsync([.. keys, Entra("fresh")]);
        var model = test.Model;
        Age(model, keys.Take(2));
        model.FoldedRoles(Sample.TenantKey, PanelTab.All).Rare.Should().BeEmpty();
        Age(model, keys);
        var folded = model.FoldedRoles(Sample.TenantKey, PanelTab.All);
        folded.Rare.Select(r => r.Key).Should().Equal(keys);
        folded.Main.Select(r => r.Key).Should().Equal(Entra("fresh"));
        model.SearchQuery = "R-";
        var searching = model.FoldedRoles(Sample.TenantKey, PanelTab.All);
        searching.Rare.Should().BeEmpty();
        searching.Main.Should().HaveCount(4);
    }

    [Fact]
    public async Task RareScopeHeaderSelectsOnlyItsOwnRoles()
    {
        var rare = Enumerable.Range(1, 3).Select(i => Azure($"r{i}")).ToList();
        var fresh = Azure("fresh");
        using var test = await SeededAsync([.. rare, fresh]);
        var model = test.Model;
        Age(model, rare);
        const string scope = "/subscriptions/s1";

        model.ToggleSubtree(model.ScopeNodeIn(Sample.TenantKey, scope, rare: true)!);
        model.Selection.Should().BeEquivalentTo(rare);

        model.Selection.Clear();
        model.ToggleSubtree(model.ScopeNodeIn(Sample.TenantKey, scope, rare: false)!);
        model.Selection.Should().BeEquivalentTo([fresh]);
    }

    [Fact]
    public async Task ExpandedStateIsPerTenantAndTab()
    {
        using var test = await SeededAsync([]);
        var model = test.Model;
        model.IsRarelyUsedExpanded(Sample.TenantKey, PanelTab.Roles).Should().BeFalse();
        model.ToggleRarelyUsed(Sample.TenantKey, PanelTab.Roles);
        model.IsRarelyUsedExpanded(Sample.TenantKey, PanelTab.Roles).Should().BeTrue();
        model.IsRarelyUsedExpanded(Sample.TenantKey, PanelTab.Azure).Should().BeFalse();
        model.ToggleRarelyUsed(Sample.TenantKey, PanelTab.Roles);
        model.IsRarelyUsedExpanded(Sample.TenantKey, PanelTab.Roles).Should().BeFalse();
    }

    [Fact]
    public async Task CollapsedGroupIsNotInListRows()
    {
        var keys = Enumerable.Range(1, 3).Select(i => Entra($"r{i}")).ToList();
        var fresh = Entra("fresh");
        using var test = await SeededAsync([.. keys, fresh]);
        var model = test.Model;
        Age(model, keys);
        model.ListRows(Sample.TenantKey).Should().Equal(fresh);
        model.ToggleRarelyUsed(Sample.TenantKey, PanelTab.Roles);
        model.ListRows(Sample.TenantKey).Should().BeEquivalentTo([.. keys, fresh]);
        model.ToggleRarelyUsed(Sample.TenantKey, PanelTab.Roles);
        model.ListRows(Sample.TenantKey).Should().Equal(fresh);
    }

    [Fact]
    public async Task CollapsedAzureGroupIsNotInListRows()
    {
        var keys = Enumerable.Range(1, 3).Select(i => Azure($"r{i}")).ToList();
        var fresh = Azure("fresh");
        using var test = await SeededAsync([.. keys, fresh]);
        var model = test.Model;
        Age(model, keys);
        model.ListRows(Sample.TenantKey).Should().Equal(fresh);
        model.ToggleRarelyUsed(Sample.TenantKey, PanelTab.Azure);
        model.ListRows(Sample.TenantKey).Should().BeEquivalentTo([.. keys, fresh]);
    }

    // Suggestions

    [Fact]
    public async Task NoSuggestionsWhenSidebarIsFull()
    {
        using var test = await SeededAsync([Sample.EntraKey]);
        var model = test.Model;
        await ActivateDirectlyAsync(model, Sample.EntraKey, 3);
        for (var i = 0; i < ProfilePins.Limit; i++)
        {
            model.SetPinned(model.SaveProfile($"P{i}", [Entra($"x{i}")])!.Id, true).Should().BeTrue();
        }

        model.SuggestedFavorites.Should().BeEmpty();
    }

    [Fact]
    public async Task UnstarringDismisses()
    {
        using var test = await SeededAsync([Sample.EntraKey]);
        var model = test.Model;
        await ActivateDirectlyAsync(model, Sample.EntraKey, 3);
        model.SetFavorite(Sample.EntraKey, "A", true).Should().BeTrue();
        model.SuggestedFavorites.Should().BeEmpty();
        model.SetFavorite(Sample.EntraKey, "A", false).Should().BeTrue();
        model.SuggestedFavorites.Should().BeEmpty();
    }

    [Fact]
    public async Task ShowingASuggestionOpensItsCardInTheRoleList()
    {
        using var test = await SeededAsync([Sample.EntraKey, Sample.GroupKey]);
        var model = test.Model;
        model.Active[Sample.GroupKey] = Sample.Assignment(Sample.GroupKey);
        model.PanelTab = PanelTab.Groups;
        model.ShowSuggestion(Sample.EntraKey);
        model.PanelContent.Should().Be(new PanelContent.RoleList());
        model.ListRows(Sample.TenantKey).Should().Contain(Sample.EntraKey);
        model.ExpandedActivation.Should().Be(new ActivationCardHost(Sample.EntraKey, ActivationCardPlace.RoleList));
    }

    [Fact]
    public async Task UnpinningOrDeletingAFavouriteDismisses()
    {
        using var test = await SeededAsync([Sample.EntraKey, Sample.GroupKey]);
        var model = test.Model;
        model.SetFavorite(Sample.EntraKey, "A", true).Should().BeTrue();
        model.SetFavorite(Sample.GroupKey, "G", true).Should().BeTrue();
        Guid ProfileId(RoleKey key) => model.State.Profiles.Single(p => p.Entries.Select(e => e.RoleKey).SequenceEqual([key])).Id;
        model.SetPinned(ProfileId(Sample.EntraKey), false).Should().BeTrue();
        model.State.RoleUsage.Entry(Sample.EntraKey)!.Dismissed.Should().BeTrue();
        model.DeleteProfile(ProfileId(Sample.GroupKey));
        model.State.RoleUsage.Entry(Sample.GroupKey)!.Dismissed.Should().BeTrue();

        // Not favourites: a pinned profile of two roles, an unpinned profile of one.
        var pair = model.SaveProfile("Ops", [Entra("x"), Entra("y")])!;
        model.SetPinned(pair.Id, true).Should().BeTrue();
        model.SetPinned(pair.Id, false).Should().BeTrue();
        var solo = model.SaveProfile("Solo", [Entra("z")])!;
        model.DeleteProfile(solo.Id);
        new[] { Entra("x"), Entra("y"), Entra("z") }.Should().OnlyContain(k => model.State.RoleUsage.Entry(k) == null);
    }

    [Fact]
    public async Task DismissedSuggestionStaysAwayAfterRediscovery()
    {
        using var test = await SeededAsync([Sample.EntraKey]);
        var model = test.Model;
        var role = Sample.Role(Sample.EntraKey, "A");
        await model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [role]);
        model.DismissSuggestion(Sample.EntraKey);
        await model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [Sample.Role(Sample.GroupKey, "G")]);
        await model.ObserveDiscoveredRolesAsync(Sample.TenantKey, [role]);
        await ActivateDirectlyAsync(model, Sample.EntraKey, 3);
        model.SuggestedFavorites.Should().BeEmpty();
    }
}

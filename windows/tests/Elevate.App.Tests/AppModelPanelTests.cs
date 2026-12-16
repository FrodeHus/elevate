using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelPanelTests
{
    /// <summary>Builds a model holding one Entra, one Azure and one group role in the same tenant.</summary>
    private static async Task<TestModel> ModelWithOneOfEachKindAsync()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var test = await TestModel.BootstrappedAsync(state);
        test.Model.Roles[Sample.TenantKey] =
        [
            Sample.Role(Sample.EntraKey, "Global Reader"),
            Sample.Role(Sample.AzureKey, "Owner"),
            Sample.Role(Sample.GroupKey, "Platform Admins"),
        ];
        return test;
    }

    /// <summary>Global banners never stack: startup failure, then offline, then sign-in, then update.</summary>
    [Fact]
    public void OneGlobalBannerAtATimeMostUrgentFirst()
    {
        AppModel.ChooseBanner(startupFailed: true, offline: true, signInNeeded: true, updateAvailable: true).Should().Be(PanelBanner.StartupError);
        AppModel.ChooseBanner(false, offline: true, signInNeeded: true, updateAvailable: true).Should().Be(PanelBanner.Offline);
        AppModel.ChooseBanner(false, false, signInNeeded: true, updateAvailable: true).Should().Be(PanelBanner.SignIn);
        AppModel.ChooseBanner(false, false, false, updateAvailable: true).Should().Be(PanelBanner.Update);
        AppModel.ChooseBanner(false, false, false, false).Should().Be(PanelBanner.None);
    }

    /// <summary>A read that failed in part has not shown there are no roles.</summary>
    [Fact]
    public async Task AnEmptyTenantAfterAPartlyFailedReadDoesNotClaimNoRoles()
    {
        var http = new Elevate.Core.Tests.Support.StubHttpClient();
        http.On("GET", "", """{"value":[]}""");
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http, online: true);
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [];
        model.ReadFailures.Remove(Sample.TenantKey);
        model.EmptyRolesText(Sample.Tenant()).Should().Be("No eligible roles.");
        model.ReadFailures[Sample.TenantKey] = new() { [RoleScopeKind.Group] = "refused" };
        model.EmptyRolesText(Sample.Tenant()).Should().Be("Some roles couldn't load.");
    }

    [Fact]
    public async Task RolesForTabFilterByKind()
    {
        using var test = await ModelWithOneOfEachKindAsync();
        var model = test.Model;
        model.RolesFor(Sample.TenantKey, PanelTab.Roles).Select(r => r.DisplayName).Should().Equal("Global Reader");
        model.RolesFor(Sample.TenantKey, PanelTab.Azure).Select(r => r.DisplayName).Should().Equal("Owner");
        model.RolesFor(Sample.TenantKey, PanelTab.Groups).Select(r => r.DisplayName).Should().Equal("Platform Admins");
    }

    [Fact]
    public async Task VisibleIdentitiesDropsAccountsWithoutAMatchWhileFiltering()
    {
        var state = new AppState
        {
            Identities = [Sample.Identity("id-1"), Sample.Identity("id-2")],
            Tenants = [Sample.Tenant(identityId: "id-1"), Sample.Tenant(identityId: "id-2", tenantId: "tenant-2")],
        };
        using var test = await TestModel.BootstrappedAsync(state);
        var model = test.Model;
        var otherKey = new TenantKey("id-2", "tenant-2");
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Global Reader")];
        model.Roles[otherKey] =
        [
            Sample.Role(Sample.Key(new EntraDirectoryScope("other", "/"), identityId: "id-2", tenantId: "tenant-2"), "Billing Admin"),
        ];

        model.VisibleIdentities.Select(i => i.Id).Should().Equal("id-1", "id-2");
        model.SearchQuery = "billing";
        model.VisibleIdentities.Select(i => i.Id).Should().Equal("id-2");
        model.VisibleTenants("id-1").Should().BeEmpty();
    }

    [Fact]
    public async Task ActiveAssignmentsIgnoreTheTabWhileTheTabCountsStayPerKind()
    {
        using var test = await ModelWithOneOfEachKindAsync();
        var model = test.Model;
        model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey);
        model.Active[Sample.AzureKey] = Sample.Assignment(Sample.AzureKey);
        model.Active[Sample.GroupKey] = Sample.Assignment(Sample.GroupKey);
        model.PanelTab = PanelTab.Roles;
        model.ActiveAssignments(null).Should().HaveCount(3);
        model.PanelTab = PanelTab.Azure;
        model.ActiveAssignments(null).Should().HaveCount(3);
        model.ActiveCount(PanelTab.Groups).Should().Be(1);
    }

    [Fact]
    public async Task ATenantsActiveListFollowsTheTab()
    {
        using var test = await ModelWithOneOfEachKindAsync();
        var model = test.Model;
        model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey);
        model.Active[Sample.AzureKey] = Sample.Assignment(Sample.AzureKey);
        model.Active[Sample.GroupKey] = Sample.Assignment(Sample.GroupKey);
        model.PanelTab = PanelTab.Azure;
        model.ActiveRows(Sample.TenantKey).Select(a => a.RoleKey).Should().Equal(Sample.AzureKey);
        model.PanelTab = PanelTab.Apps;
        model.ActiveRows(Sample.TenantKey).Should().BeEmpty();
        model.PanelTab = PanelTab.All;
        model.ActiveRows(Sample.TenantKey).Should().HaveCount(3);
    }

    [Fact]
    public async Task CanActivateIsFalseForAnEntraRoleOnAFirstPartyIdentity()
    {
        using var test = await TestModel.BootstrappedAsync();
        var model = test.Model;
        // Set after bootstrap, which reconciles identities against the token caches.
        model.State.Identities.Add(Sample.Identity(method: SignInMethod.AzureCLI));
        model.State.Tenants.Add(Sample.Tenant());

        model.CanActivate(Sample.EntraKey).Should().BeFalse();
        model.EntraViewOnlyReason(Sample.TenantKey).Should().NotBeNull();
        // Azure resource roles go through ARM and stay activatable with the same account.
        model.CanActivate(Sample.AzureKey).Should().BeTrue();
    }

    [Fact]
    public async Task PanelTabIsPersistedInSettings()
    {
        using var test = await TestModel.BootstrappedAsync();
        test.Model.PanelTab = PanelTab.Groups;
        new AppSettings(test.Directory).PanelTab.Should().Be(PanelTab.Groups);
        // Apps is not written: an older release cannot read it and would reset every setting.
        test.Model.PanelTab = PanelTab.Apps;
        new AppSettings(test.Directory).PanelTab.Should().Be(PanelTab.All);
    }

    [Fact]
    public async Task AllTabShowsEveryKindInOrder()
    {
        using var test = await ModelWithOneOfEachKindAsync();
        var model = test.Model;
        model.PanelTab = PanelTab.All;
        model.RolesFor(Sample.TenantKey, PanelTab.All).Should().HaveCount(3);
        model.ListRows(Sample.TenantKey).Should().Equal(Sample.EntraKey, Sample.AzureKey, Sample.GroupKey);
        AppModel.Title(PanelTab.All).Should().Be("All");
    }

    [Fact]
    public void TabDefaultsToAllWhenNothingIsStored()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            new AppSettings(dir).PanelTab.Should().Be(PanelTab.All);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ATabChosenWithTheCurrentBuildIsKept()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"panelTab\":\"roles\",\"collapsedProfiles\":false}");
            new AppSettings(dir).PanelTab.Should().Be(PanelTab.Roles);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ARolesTabFromTheOldReleaseCountsAsNotChosen()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"panelTab\":\"roles\"}");
            var settings = new AppSettings(dir);
            settings.PanelTab.Should().Be(PanelTab.All);

            // Saving marks the file as written by this build, so a later Entra choice sticks.
            settings.PanelTab = PanelTab.Roles;
            new AppSettings(dir).PanelTab.Should().Be(PanelTab.Roles);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheAllTabIsNotWrittenSoAnOlderReleaseCanStillReadTheFile()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var settings = new AppSettings(dir);
            settings.CollapsedActive = true;
            File.ReadAllText(Path.Combine(dir, "settings.json")).Should().NotContain("panelTab");
            new AppSettings(dir).PanelTab.Should().Be(PanelTab.All);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task GroupCaptionNamesMembershipAndOwnership()
    {
        using var test = await ModelWithOneOfEachKindAsync();
        var model = test.Model;
        model.GroupCaption(Sample.GroupKey).Should().Be("Group membership");
        model.GroupCaption(Sample.Key(new GroupScope("group-1", GroupAccess.Owner))).Should().Be("Group ownership");
        model.GroupCaption(Sample.EntraKey).Should().BeNull();
    }
}

public class AppModelSelectionTests
{
    private static async Task<TestModel> SelectedModelAsync()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var test = await TestModel.BootstrappedAsync(state);
        var model = test.Model;
        model.Roles[Sample.TenantKey] =
        [
            Sample.Role(Sample.EntraKey, "Global Reader"),
            Sample.Role(Sample.AzureKey, "Owner"),
            Sample.Role(Sample.GroupKey, "Platform Admins"),
        ];
        model.SelectMode = true;
        model.ToggleSelection(Sample.EntraKey);
        model.ToggleSelection(Sample.AzureKey);
        model.ToggleSelection(Sample.GroupKey);
        return test;
    }

    [Fact]
    public async Task SelectionSurvivesATabChangeAndASearchChange()
    {
        using var test = await SelectedModelAsync();
        var model = test.Model;
        model.SelectionCount.Should().Be(3);

        model.PanelTab = PanelTab.Azure;
        model.SelectionCount.Should().Be(3); // a selection may span pivots

        model.SearchQuery = "owner";
        model.SelectionCount.Should().Be(3); // a search only hides rows
        model.SearchQuery = string.Empty;
        model.SelectionCount.Should().Be(3);
    }

    [Fact]
    public async Task SelectionBreakdownCountsEachKind()
    {
        using var test = await SelectedModelAsync();
        var model = test.Model;
        model.SelectionBreakdown.Should().Be((1, 1, 1, 0));
        model.SelectionNoun.Should().Be("item");

        model.ToggleSelection(Sample.EntraKey);
        model.ToggleSelection(Sample.AzureKey);
        model.SelectionBreakdown.Should().Be((0, 0, 1, 0));
        model.SelectionNoun.Should().Be("group");
    }

    [Fact]
    public async Task LeavingSelectModeClearsTheSelection()
    {
        using var test = await SelectedModelAsync();
        test.Model.SelectMode = false;
        test.Model.Selection.Should().BeEmpty();
    }
}

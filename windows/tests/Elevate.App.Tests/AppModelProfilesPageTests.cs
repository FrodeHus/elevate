using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>The profile library and editor as pages in the flyout: where Back goes, and what the draft keeps.</summary>
public class AppModelProfilesPageTests
{
    private static AppState State() => new() { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };

    [Fact]
    public async Task BackStepsFromAddRolesToTheEditorToTheLibraryAndOut()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        var before = model.PanelContent;
        model.OpenProfiles();
        model.PanelContent.Should().Be(new PanelContent.Profiles(new ProfilesPage.Library()));
        model.StartNewProfile();
        model.ProfileNameDraft = "Morning";
        model.CreateProfileFromDraft().Should().BeTrue();
        var id = model.Profiles.Single(p => p.Name == "Morning").Id;
        model.PanelContent.Should().Be(new PanelContent.Profiles(new ProfilesPage.Edit(id)));
        model.OpenAddProfileRoles();
        model.AddingProfileRoles.Should().BeTrue();
        model.HandleEscape().Should().BeTrue();
        model.AddingProfileRoles.Should().BeFalse();
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Profiles(new ProfilesPage.Library()));
        model.ProfilesSearch = "x";
        model.HandleEscape().Should().BeTrue();
        model.ProfilesSearch.Should().BeEmpty();
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(before);
    }

    [Fact]
    public async Task EditOpenedFromAMenuKeepsItsDraftAndReturnsThere()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        var a = model.SaveProfile("A", [])!;
        var before = model.PanelContent;
        model.OpenProfiles(a.Id);
        model.ProfileNameDraft = "Renamed";
        model.PanelClosed();
        model.PanelOpened();
        model.PanelContent.Should().Be(new PanelContent.Profiles(new ProfilesPage.Edit(a.Id)));
        model.ProfileNameDraft.Should().Be("Renamed");
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(before);
        model.Profile(a.Id)!.Name.Should().Be("Renamed");
        model.OpenProfiles();
        model.Select(new PanelSelection.AllTenants());
        model.ProfilesPage.Should().BeNull();
    }

    [Fact]
    public async Task LeavingByTheSidebarStoresATypedName()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        var a = model.SaveProfile("A", [])!;
        model.OpenProfiles(a.Id);
        model.ProfileNameDraft = "Typed";
        model.Select(new PanelSelection.AllTenants());
        model.Profile(a.Id)!.Name.Should().Be("Typed");
    }
}

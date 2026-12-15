using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>The Known roles page over a manual-roles tenant: its draft, its Back steps and what it saves.</summary>
public class AppModelKnownRolesTests
{
    private static AppState State() => new()
    {
        Identities = [Sample.Identity()],
        Tenants = [Sample.Tenant() with { DiscoveryMode = DiscoveryMode.ManualRoles }],
        ManualRoles = [new ManualRole(Sample.TenantKey, new EntraDirectoryScope("t-1", "/"), "Reader")],
    };

    [Fact]
    public async Task TheDraftStartsFromWhatIsSavedAndSavesOnlyFilledRows()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        model.OpenKnownRoles(Sample.TenantKey);
        model.PanelContent.Should().Be(new PanelContent.KnownRoles(Sample.TenantKey));
        model.KnownRolesDraft!.Entra.Should().BeEquivalentTo(["t-1"]);
        model.KnownRolesDraft.Azure.Add(new KnownRolesDraft.AzureRow { Scope = " /subscriptions/1 ", RoleName = "Owner" });
        model.KnownRolesDraft.Azure.Add(new KnownRolesDraft.AzureRow { Scope = "", RoleName = "Reader" });
        model.KnownRolesDraft.Groups.Add(new KnownRolesDraft.GroupRow { GroupId = "g-1" });
        model.KnownRolesDraft.Groups.Add(new KnownRolesDraft.GroupRow { GroupId = "  " });
        model.KnownRolesDraft.Count.Should().Be(3);

        model.SaveKnownRoles(new Dictionary<string, string>());
        model.KnownRolesDraft.Should().BeNull();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Sample.TenantKey));
        var saved = model.ManualRoles(Sample.TenantKey);
        saved.Select(m => m.DisplayName).Should().Equal("Reader", "Owner", "g-1");
        saved.Should().Contain(m => m.Scope.Equals(new AzureResourceScope("/subscriptions/1", "Owner")));
    }

    [Fact]
    public async Task EscapeClearsTheSearchThenLeavesWithoutSaving()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        model.OpenKnownRoles(Sample.TenantKey);
        model.KnownRolesDraft!.Entra.Add("t-9");
        model.KnownRolesDraft.Search = "admin";
        model.HandleEscape().Should().BeTrue();
        model.KnownRolesDraft!.Search.Should().BeEmpty();
        model.PanelContent.Should().Be(new PanelContent.KnownRoles(Sample.TenantKey));
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Sample.TenantKey));
        model.ManualRoles(Sample.TenantKey).Should().ContainSingle();
    }
}

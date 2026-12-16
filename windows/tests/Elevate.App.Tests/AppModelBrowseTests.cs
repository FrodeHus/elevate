using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>
/// The plan's acceptance fixture: two accounts, two tenants, two subscriptions, and one
/// entitlement active twice. All rows are synthetic.
/// </summary>
public class AppModelBrowseTests
{
    private const string P = "/subscriptions/pppppppp-0000-0000-0000-000000000001";
    private const string D = "/subscriptions/dddddddd-0000-0000-0000-000000000002";
    private const string Sec = "/subscriptions/ssssssss-0000-0000-0000-000000000003";
    private static readonly TenantKey AT1 = new("A", "T1");
    private static readonly TenantKey BT1 = new("B", "T1");
    private static readonly TenantKey AT2 = new("A", "T2");
    private static readonly RoleKey GlobalReader = new("A", "T1", new EntraDirectoryScope("global-reader", "/"));

    private static RoleKey Owner(string scope, TenantKey tenant) => new(tenant.IdentityId, tenant.TenantId, new AzureResourceScope(scope, "owner"));

    private static EligibleRole Role(RoleKey key, string name, string? detail = null) =>
        new(key, name, RoleSource.Discovered, RolePolicy.ManualDefault, detail);

    private static ActiveAssignment On(RoleKey key, string schedule, double minutes, AssignmentSource source, string caption) =>
        new(key, $"i-{schedule}", DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(minutes), AssignmentStatus.Active, schedule)
        {
            Source = source, RoleName = "Owner", ScopeCaption = caption,
        };

    private static async Task<TestModel> FixtureAsync()
    {
        var state = new AppState
        {
            Identities = [Sample.Identity("A"), Sample.Identity("B")],
            Tenants = [Sample.Tenant("A", "T1"), Sample.Tenant("A", "T2", "Fabrikam"), Sample.Tenant("B", "T1")],
        };
        var test = await TestModel.BootstrappedAsync(state);
        var model = test.Model;
        model.Roles[AT1] =
        [
            Role(Owner(P, AT1), "Owner", "Production · subscription"),
            Role(Owner(D, AT1), "Owner", "Development · subscription"),
            Role(GlobalReader, "Global Reader"),
        ];
        var direct = On(Owner(P, AT1), "s-direct", 42, AssignmentSource.Direct, "Production · subscription");
        model.Active.Upsert(direct);
        model.Active.Upsert(On(Owner(P, AT1), "s-ops", 18, new AssignmentSource(true, "Ops"), "Production · subscription"));
        model.Active.Upsert(On(Owner(P, BT1), "s-b", 65, AssignmentSource.Direct, "Production · subscription"));
        model.Active.Upsert(On(Owner(Sec, AT2), "s-sec", 28, AssignmentSource.Direct, "Security · subscription"));
        // A refresh hands over the first instance a second time; its eligibility is already listed.
        model.Active.Upsert(direct with { AssignmentId = "i-direct-again" });
        model.Browsing = true;
        return test;
    }

    private static int Count(AppModel model, PanelTab tab = PanelTab.All, StatusFilter status = StatusFilter.All)
    {
        model.PanelTab = tab;
        model.StatusFilter = status;
        return model.BrowseRowCount;
    }

    [Fact]
    public async Task TotalsCountEveryInstanceOnce()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        Count(model).Should().Be(6);
        Count(model, status: StatusFilter.Active).Should().Be(4);
        Count(model, status: StatusFilter.Eligible).Should().Be(2);
        Count(model, PanelTab.Azure).Should().Be(5);
        Count(model, PanelTab.Roles).Should().Be(1);
        model.TotalActiveCount.Should().Be(4);

        model.PanelTab = PanelTab.All;
        model.RowCounts(model.RolesFor(AT1, PanelTab.All)).Should().Be((4, 2));
        // The sibling instances are separate lines with their own identity and path.
        var production = model.BrowseRows(AT1, PanelTab.Azure).Where(r => r.Role.Key == Owner(P, AT1)).ToList();
        production.Should().HaveCount(2);
        production.Select(r => r.Assignment!.Id).Should().OnlyHaveUniqueItems();
        production.Select(r => RoleCaption.Source(r.Role, r.Assignment)).Should().BeEquivalentTo(["Direct", "via Ops"]);
    }

    [Fact]
    public async Task ActiveAccessGroupsByAccountAndTenantAndSearchesWithin()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.OpenActiveOverview();
        model.ActiveAccessGroups.Select(g => (g.Tenant, g.Rows.Count)).Should().Equal((AT1, 2), (AT2, 1), (BT1, 1));

        model.SearchQuery = "Production";
        model.PanelContent.Should().Be(new PanelContent.Home());
        model.ActiveAccessGroups.Sum(g => g.Rows.Count).Should().Be(3);
        model.TotalActiveCount.Should().Be(4, because: "the sidebar total does not follow the search");
    }

    [Fact]
    public async Task ASubscriptionChoiceIsClearedOnLeavingAzureAndResetPutsEverythingBack()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.PanelTab = PanelTab.Azure;
        var production = model.Subscriptions(AT1).Single(s => s.Name == "Production");
        model.SubscriptionFilter = production.Choice;
        model.StatusFilter = StatusFilter.Active;
        model.SearchQuery = "owner";
        model.BrowseRowCount.Should().Be(2, because: "the same name under another account is another subscription");

        model.PanelTab = PanelTab.Roles;
        model.SubscriptionFilter.Should().BeNull();
        model.StatusFilter.Should().Be(StatusFilter.Active, because: "status and search survive a change of kind");
        model.SearchQuery.Should().Be("owner");

        model.ResetFilters();
        model.BrowseRowCount.Should().Be(6);
    }

    [Fact]
    public async Task EachTenantRemembersItsKindApartFromAllTenants()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.PanelTab = PanelTab.Groups;
        model.Select(new PanelSelection.Tenant(AT1));
        model.PanelTab.Should().Be(PanelTab.All);
        model.PanelTab = PanelTab.Azure;
        model.Select(new PanelSelection.AllTenants());
        model.PanelTab.Should().Be(PanelTab.Groups);
        model.Select(new PanelSelection.Tenant(AT1));
        model.PanelTab.Should().Be(PanelTab.Azure);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(100, false)]
    public async Task SubscriptionsOpenByDefaultUpToThreeAndOnlyActiveOnesBeyond(int count, bool idleOpen)
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.Active.Clear();
        string Scope(int i) => $"/subscriptions/{i:D8}-0000-0000-0000-000000000000";
        model.Roles[AT1] = [.. Enumerable.Range(0, count).Select(i => Role(Owner(Scope(i), AT1), "Owner", $"Sub {i} · subscription"))];
        model.Active.Upsert(On(Owner(Scope(0), AT1), "s0", 30, AssignmentSource.Direct, "Sub 0 · subscription"));
        var tree = model.AzureTree(AT1);
        tree.Should().HaveCount(count);

        var active = tree.Single(n => n.Scope == Scope(0));
        model.IsScopeCollapsed(AT1, active).Should().BeFalse();
        if (count > 1)
        {
            model.IsScopeCollapsed(AT1, tree.First(n => n.Scope != Scope(0))).Should().Be(!idleOpen);
        }

        // A manual choice wins and is shared by All and Azure; a search reveals without rewriting it.
        model.ToggleScope(AT1, active);
        model.IsScopeCollapsed(AT1, active).Should().BeTrue();
        model.SearchQuery = "owner";
        model.IsScopeCollapsed(AT1, active).Should().BeFalse();
        model.ToggleScope(AT1, active);
        model.SearchQuery = string.Empty;
        model.IsScopeCollapsed(AT1, active).Should().BeTrue();
    }

    [Fact]
    public async Task AllAndAzureListTheSameAzureRowsAndScopesStayWhereTheyAre()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        var rg = P + "/resourceGroups/RG-Networking";
        const string mg = "/providers/Microsoft.Management/managementGroups/platform";
        // A second subscription with the same display name.
        const string twin = "/subscriptions/tttttttt-0000-0000-0000-000000000009";
        static RoleKey Key(string scope) => new("A", "T1", new AzureResourceScope(scope, "reader"));
        RoleKey onRg = Key(rg), onMg = Key(mg), onTwin = Key(twin);
        model.Roles[AT1] =
        [
            .. model.Roles[AT1],
            Role(Key(rg), "Reader", "RG-Networking · resource group"),
            Role(Key(mg), "Reader", "Platform · management group"),
            Role(Key(twin), "Reader", "Production · subscription"),
        ];
        model.Select(new PanelSelection.Tenant(AT1));

        static (RoleKey, AssignmentId?) Id(BrowseRow r) => (r.Role.Key, r.Assignment?.Id);
        var inAll = model.BrowseRows(AT1, PanelTab.All).Where(r => r.Role.Key.Scope is AzureResourceScope).Select(Id).ToList();
        model.PanelTab = PanelTab.Azure;
        model.BrowseRows(AT1, PanelTab.Azure).Select(Id).Should().BeEquivalentTo(inAll);
        inAll.Should().HaveCount(6);

        // Two subscriptions share a name: each is its own choice, told apart on sight.
        var named = model.Subscriptions(AT1).Where(s => s.Name == "Production").ToList();
        named.Should().HaveCount(2);
        var labels = AppModel.SubscriptionLabels(model.Subscriptions(AT1));
        named.Select(s => labels[s.Choice]).Should().OnlyHaveUniqueItems();
        labels.Values.Should().Contain("Development");

        // Production holds its own rows and its child scope's, never the management group's or its twin's.
        var production = named.Single(s => s.Choice.Scope == P);
        model.SubscriptionFilter = production.Choice;
        var under = model.BrowseRows(AT1, PanelTab.Azure);
        under.Should().HaveCount(3);
        under.Should().Contain(r => r.Role.Key == onRg);
        under.Should().NotContain(r => r.Role.Key == onMg || r.Role.Key == onTwin);

        // All subscriptions lists the management group role under its own scope.
        model.SubscriptionFilter = null;
        model.AzureTree(model.RolesFor(AT1, PanelTab.Azure)).Should().Contain(n => n.Kind == ArmScopeKind.ManagementGroup);

        // A search on the subscription's name finds the role on the scope beneath it.
        model.SearchQuery = "Production";
        model.BrowseRows(AT1, PanelTab.Azure).Should().Contain(r => r.Role.Key == onRg);
        model.SearchQuery = "RG-Networking";
        model.BrowseRows(AT1, PanelTab.Azure).Select(r => r.Role.Key).Should().Equal(onRg);
        model.SearchQuery = "Ops";
        model.BrowseRows(AT1, PanelTab.Azure).Select(r => r.Role.Key).Should().Equal(Owner(P, AT1), Owner(P, AT1));
    }

    [Fact]
    public async Task DeactivatingOneInstanceIsRefusedWhenTheRoleAloneIsNamed()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        await model.DeactivateAsync(Owner(P, AT1));
        model.Active.Instances(Owner(P, AT1)).Should().HaveCount(2, because: "the role alone does not say which assignment");
        test.Http.Requests.Where(r => r.Method != "GET").Should().BeEmpty();
    }
}

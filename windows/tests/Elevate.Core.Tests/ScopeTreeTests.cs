using Elevate.Core.Models;
using Elevate.Core.Support;
using FluentAssertions;

namespace Elevate.Core.Tests;

public class ScopeTreeTests
{
    private const string SubA = "/subscriptions/aaaaaaaa-0000-0000-0000-000000000000";
    private const string SubB = "/subscriptions/bbbbbbbb-0000-0000-0000-000000000000";
    private const string Mg = "/providers/Microsoft.Management/managementGroups/platform";

    private static EligibleRole Role(string name, string scope, string? detail = null) =>
        new(new RoleKey("i", "t", new AzureResourceScope(scope, "rd-" + name)),
            name, RoleSource.Discovered, RolePolicy.ManualDefault, Detail: detail);

    [Fact]
    public void Build_NestsResourceGroupsUnderTheirSubscription()
    {
        var tree = ScopeTree.Build(
        [
            Role("Contributor", SubA + "/resourceGroups/prod", "prod · resource group"),
            Role("Reader", SubA + "/resourceGroups/test", "test · resource group"),
            Role("Owner", SubA, "Platform · subscription"),
        ]);

        tree.Should().ContainSingle();
        var sub = tree[0];
        sub.Kind.Should().Be(ArmScopeKind.Subscription);
        sub.Title.Should().Be("Platform", because: "the role held on the subscription itself carries its caption");
        sub.Roles.Select(r => r.DisplayName).Should().Equal("Owner");
        sub.Children.Select(c => c.Title).Should().Equal("prod", "test");
        sub.RoleCount.Should().Be(3);
    }

    [Fact]
    public void Build_ShowsTheArmNameWhenNoRoleSitsOnTheScopeItself()
    {
        var tree = ScopeTree.Build(
        [
            Role("Contributor", SubA + "/resourceGroups/prod", "prod · resource group"),
            Role("Reader", SubA + "/resourceGroups/test", "test · resource group"),
        ]);

        // Nothing is eligible on the subscription, so the service never named it.
        tree[0].DisplayName.Should().BeNull();
        tree[0].Title.Should().Be("aaaaaaaa-0000-0000-0000-000000000000");
    }

    [Fact]
    public void Build_PutsManagementGroupsBesideSubscriptionsRatherThanAboveThem()
    {
        // ARM never repeats the management group in a subscription's scope, so the string cannot
        // tell us the subscription sits under it.
        var tree = ScopeTree.Build([Role("Reader", Mg, "Platform · management group"), Role("Owner", SubA, "A · subscription")]);
        tree.Select(n => n.Kind).Should().Equal(ArmScopeKind.ManagementGroup, ArmScopeKind.Subscription);
    }

    [Fact]
    public void Build_IgnoresRolesThatAreNotAzureResourceRoles()
    {
        var entra = new EligibleRole(
            new RoleKey("i", "t", new EntraDirectoryScope("rd", "/")), "Global Reader", RoleSource.Discovered, RolePolicy.ManualDefault);
        ScopeTree.Build([entra, Role("Owner", SubA)]).Should().ContainSingle();
    }

    [Fact]
    public void Build_SortsRootsByKindThenTitle()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubB, "Zulu · subscription"),
            Role("Owner", SubA, "Alpha · subscription"),
            Role("Reader", Mg, "Platform · management group"),
        ]);
        tree.Select(n => n.Title).Should().Equal("Platform", "Alpha", "Zulu");
    }

    [Fact]
    public void Flatten_ASubscriptionAlwaysGetsAHeadingAndALoneChildScopeStaysInline()
    {
        // The heading is the context its rows are read in, and what collapses when there are many.
        var tree = ScopeTree.Build([Role("Contributor", SubA, "Alpha · subscription"), Role("Reader", SubB + "/resourceGroups/net", "net · resource group")]);
        var rows = ScopeTree.Flatten(tree);

        rows.Select(r => (r.Depth, r.IsScope)).Should().Equal((0, true), (1, false), (0, true), (1, false));
        rows[2].Node!.Kind.Should().Be(ArmScopeKind.Subscription);
        // The resource group has one role and branches nowhere: its row stands in for it.
        rows[3].Node!.Kind.Should().Be(ArmScopeKind.ResourceGroup);
    }

    [Fact]
    public void Flatten_DrawsAHeaderAsSoonAsAScopeHasSomethingToBranchInto()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubA, "Alpha · subscription"),
            Role("Contributor", SubA + "/resourceGroups/prod", "prod · resource group"),
        ]);
        var rows = ScopeTree.Flatten(tree);

        rows.Select(r => (r.Depth, r.IsScope, r.Role?.DisplayName)).Should().Equal(
            (0, true, null),
            (1, false, "Owner"),
            (1, false, "Contributor"));
    }

    [Fact]
    public void Flatten_DrawsAHeaderWhenOneScopeHoldsSeveralRoles()
    {
        var tree = ScopeTree.Build([Role("Owner", SubA, "Alpha · subscription"), Role("Reader", SubA, "Alpha · subscription")]);
        var rows = ScopeTree.Flatten(tree);
        rows[0].IsScope.Should().BeTrue();
        rows.Skip(1).Select(r => r.Role!.DisplayName).Should().Equal("Owner", "Reader");
    }

    [Fact]
    public void Flatten_StopsAtACollapsedNode()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubA, "Alpha · subscription"),
            Role("Contributor", SubA + "/resourceGroups/prod", "prod · resource group"),
        ]);
        var rows = ScopeTree.Flatten(tree, n => n.Scope == SubA);

        rows.Should().ContainSingle();
        rows[0].IsScope.Should().BeTrue();
    }

    [Fact]
    public void Flatten_NestsAResourceUnderItsResourceGroup()
    {
        var rg = SubA + "/resourceGroups/prod";
        var tree = ScopeTree.Build(
        [
            Role("Owner", rg, "prod · resource group"),
            Role("Reader", rg + "/providers/Microsoft.Compute/virtualMachines/web01", "web01 · virtualmachines"),
            Role("Reader", rg + "/providers/Microsoft.Compute/virtualMachines/web02", "web02 · virtualmachines"),
        ]);
        var rows = ScopeTree.Flatten(tree);

        // The subscription keeps its heading even though it only leads to one child.
        rows.Select(r => (r.Depth, r.IsScope)).Should().Equal(
            (0, true), (1, true), (2, false), (2, false), (2, false));
        rows[0].Node!.Kind.Should().Be(ArmScopeKind.Subscription);
        rows[1].Node!.Kind.Should().Be(ArmScopeKind.ResourceGroup);
    }

    [Fact]
    public void Build_FoldsAPassThroughScopeIntoTheNodeBelowIt()
    {
        var vm = SubA + "/resourceGroups/prod/providers/Microsoft.Compute/virtualMachines/web01";
        var tree = ScopeTree.Build(
        [
            Role("Owner", vm, "web01 · virtualmachines"),
            Role("Reader", vm, "web01 · virtualmachines"),
        ]);

        // A subscription is never folded; the resource group that only passes through is.
        tree.Should().ContainSingle();
        tree[0].Kind.Should().Be(ArmScopeKind.Subscription);
        var folded = tree[0].Children[0];
        folded.Kind.Should().Be(ArmScopeKind.Resource);
        folded.Ancestors.Should().Equal("prod");
        folded.Path.Should().Be("prod / web01");
        folded.Scope.Should().Be(vm, because: "selecting the folded node must still reach the same subtree");
    }

    [Fact]
    public void Build_DoesNotFoldAScopeThatHoldsARoleOfItsOwn()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubA, "Alpha · subscription"),
            Role("Reader", SubA + "/resourceGroups/prod", "prod · resource group"),
        ]);
        tree[0].Kind.Should().Be(ArmScopeKind.Subscription);
        tree[0].Ancestors.Should().BeEmpty();
    }

    [Fact]
    public void Build_DoesNotFoldAScopeThatBranches()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubA + "/resourceGroups/prod", "prod · resource group"),
            Role("Reader", SubA + "/resourceGroups/test", "test · resource group"),
        ]);
        tree[0].Kind.Should().Be(ArmScopeKind.Subscription);
        tree[0].Children.Should().HaveCount(2);
    }

    [Fact]
    public void AllRoles_ReachesEverythingBelowTheNode()
    {
        var tree = ScopeTree.Build(
        [
            Role("Owner", SubA, "Alpha · subscription"),
            Role("Contributor", SubA + "/resourceGroups/prod", "prod · resource group"),
            Role("Reader", SubA + "/resourceGroups/prod/providers/Microsoft.Compute/virtualMachines/web01", "web01 · vm"),
        ]);
        tree[0].AllRoles.Select(r => r.DisplayName).Should().BeEquivalentTo("Owner", "Contributor", "Reader");
        tree[0].RoleCount.Should().Be(3);
    }
}

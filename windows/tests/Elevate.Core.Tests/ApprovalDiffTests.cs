using Elevate.Core.Models;
using Elevate.Core.Support;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.Core.Tests;

/// <summary>Port of the Swift <c>ApprovalDiffTests</c>.</summary>
public class ApprovalDiffTests
{
    private static readonly TenantKey Tenant = new("id1", "t1");

    private static ApprovalRequest Request(string id, string tenant = "t1", RoleScopeKind kind = RoleScopeKind.EntraDirectory) =>
        new(id, new TenantKey("id1", tenant), kind, ApprovalAction.Activate, "Reader", "Ann");

    private static HashSet<ApprovalKey> Seen(params string[] ids) => [.. ids.Select(id => Request(id).Key)];

    private static readonly HashSet<string> NoLegacy = [];

    [Fact]
    public void ReturnsUnseenRequestsInInputOrder()
    {
        var current = new[] { Request("c"), Request("a"), Request("b") };
        var fresh = ApprovalDiff.NewRequests(Seen("a"), NoLegacy, current);
        fresh.Select(r => r.Id).Should().Equal("c", "b");
    }

    [Fact]
    public void ExcludesEverythingAlreadySeen()
    {
        var current = new[] { Request("a"), Request("b") };
        ApprovalDiff.NewRequests(Seen("a", "b"), NoLegacy, current).Should().BeEmpty();
    }

    [Fact]
    public void EmptyInputs()
    {
        ApprovalDiff.NewRequests(Seen(), NoLegacy, []).Should().BeEmpty();
        ApprovalDiff.NewRequests(Seen("x"), NoLegacy, []).Should().BeEmpty();
        ApprovalDiff.NewRequests(Seen(), NoLegacy, [Request("a")]).Select(r => r.Id).Should().Equal("a");
    }

    [Fact]
    public void OneIdUnderAnotherTenantOrProviderIsAnotherRequest()
    {
        var current = new[] { Request("a"), Request("a", tenant: "t2"), Request("a", kind: RoleScopeKind.Group) };
        ApprovalDiff.NewRequests(Seen("a"), NoLegacy, current).Select(r => r.Key).Should().Equal(current[1].Key, current[2].Key);
        ApprovalDiff.NewRequests(Seen(), new HashSet<string> { "a" }, [.. current, Request("b")]).Select(r => r.Id).Should().Equal("b");
    }

    private static ApprovalRequest Azure(string? scope = "/subscriptions/s1/resourceGroups/rg-payments", string? reference = "appr", ApprovalAction action = ApprovalAction.Activate) =>
        new("r", Tenant, RoleScopeKind.AzureResource, action, "Owner", "Maya", scopeCaption: "rg-payments · resource group",
            decisionRef: reference, targetId: "owner", scopePath: scope);

    [Fact]
    public void OnlyAnActivationWithAKnownTargetAndAReferenceCanBeDecided()
    {
        Azure().CanDecide.Should().BeTrue();
        Azure().PortalReason.Should().BeNull();
        foreach (var r in new[] { Azure(scope: null), Azure(reference: null), Azure(reference: ""), Azure(action: ApprovalAction.Extend), Azure(action: ApprovalAction.Renew), Azure(action: ApprovalAction.Other) })
        {
            r.CanDecide.Should().BeFalse();
            r.PortalReason.Should().NotBeNull();
        }

        Azure().SubscriptionId.Should().Be("s1");
        Azure().ScopeText("Production").Should().Be("Azure · Production / rg-payments · Resource group");
        // Without a name the id stands in; the name is never guessed.
        Azure().ScopeText().Should().Be("Azure · s1 / rg-payments · Resource group");
        Azure(scope: null).SubscriptionId.Should().BeNull();
    }

    [Theory]
    [InlineData(RoleScopeKind.EntraDirectory, null, "/", "Entra ID · Tenant-wide")]
    [InlineData(RoleScopeKind.EntraDirectory, null, "/administrativeUnits/a", "Entra ID · Scoped to /administrativeUnits/a")]
    [InlineData(RoleScopeKind.EntraDirectory, null, null, "Entra ID · Scope not reported")]
    [InlineData(RoleScopeKind.Group, null, "owner", "Group · Owner")]
    [InlineData(RoleScopeKind.Group, null, "member", "Group · Member")]
    [InlineData(RoleScopeKind.AppRole, "Payroll", "sp-1", "Application · Payroll")]
    public void ScopeTextSaysWhatKindOfAccessItIs(RoleScopeKind kind, string? caption, string? path, string expected) =>
        new ApprovalRequest("r", Tenant, kind, ApprovalAction.Activate, "X", "Y", scopeCaption: caption, targetId: "t", scopePath: path)
            .ScopeText().Should().Be(expected);

    [Fact]
    public void ModelDefaultsAndRoundTrip()
    {
        var r = new ApprovalRequest("r1", Tenant, RoleScopeKind.Group, ApprovalAction.Extend, "Ops Admins", "Bo",
            scopeCaption: "member", justification: "need it", requestedDuration: TimeSpan.FromHours(1),
            createdAt: Fixtures.Date("2026-09-04T09:00:00Z"), decisionRef: "appr-1", targetId: "g1", scopePath: "member");

        var json = Json.Serialize(r);
        Json.Deserialize<ApprovalRequest>(json).Should().Be(r);
        json.Should().Contain("\"kind\":\"group\"").And.Contain("\"action\":\"extend\"");

        var bare = new ApprovalRequest("r2", Tenant, RoleScopeKind.AzureResource, ApprovalAction.Other, "Contributor", "Cy");
        bare.ScopeCaption.Should().BeNull();
        bare.Justification.Should().BeNull();
        bare.RequestedDuration.Should().BeNull();
        bare.CreatedAt.Should().BeNull();
        bare.DecisionRef.Should().BeNull();
    }
}

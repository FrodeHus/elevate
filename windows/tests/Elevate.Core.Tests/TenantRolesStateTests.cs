using Elevate.Core.Models;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

public class TenantRolesStateTests
{
    private static TenantRolesState State(bool everRead = true, bool reading = false, bool online = true, int roles = 0,
        RoleScopeKind[]? failed = null, bool narrowing = false) =>
        new(everRead, reading, online, roles, failed ?? [], narrowing, null);

    [Fact]
    public void FirstReadIsCheckingNeverEmpty()
    {
        State(everRead: false, reading: true).Body.Should().Be(TenantRolesBody.Checking);
        State(everRead: false, online: false).Body.Should().Be(TenantRolesBody.NotCheckedOffline);
        State(everRead: false).Body.Should().Be(TenantRolesBody.NotChecked);
    }

    [Fact]
    public void NoRolesOnlyAfterEverySourceAnswered()
    {
        State().Body.Should().Be(TenantRolesBody.NoRoles);
        State(roles: 2).Body.Should().BeNull();
        State(failed: [RoleScopeKind.AzureResource]).Body.Should().BeNull();
        State(online: false).Body.Should().BeNull();
        State(narrowing: true).Body.Should().BeNull();
    }

    [Fact]
    public void PartialAndOfflineKeepTheList()
    {
        var partial = State(roles: 3, failed: [RoleScopeKind.Group, RoleScopeKind.AzureResource]);
        partial.Failed.Should().Equal(RoleScopeKind.AzureResource, RoleScopeKind.Group);
        partial.Offline.Should().BeFalse();
        var offline = State(online: false, roles: 3, failed: [RoleScopeKind.Group]);
        offline.Offline.Should().BeTrue();
        offline.Failed.Should().BeEmpty();
    }
}

using Elevate.Core.Models;
using FluentAssertions;

namespace Elevate.Core.Tests;

public class SignInCapabilitiesTests
{
    [Fact]
    public void NoEvidenceIsUnknownNotUnavailable()
    {
        new SignInCapabilities((IEnumerable<string>?)null).Should().Be(SignInCapabilities.Unknown);
        SignInCapabilities.Unknown.EntraRead.Should().Be(Capability.Unknown);
        SignInCapabilities.Unknown.AccessPackages.Should().Be(Capability.Unknown);
        // An empty report carries no evidence either.
        new SignInCapabilities([]).Should().Be(SignInCapabilities.Unknown);
    }

    [Fact]
    public void AzureCLIsReportedScopesLeaveEveryGraphFeatureUnavailable()
    {
        var c = new SignInCapabilities(
            "AuditLog.Read.All Directory.AccessAsUser.All email Group.ReadWrite.All openid profile User.ReadWrite.All".Split(' '));
        c.EntraRead.Should().Be(Capability.Unavailable);
        c.EntraActivation.Should().Be(Capability.Unavailable);
        c.Groups.Should().Be(Capability.Unavailable);
        c.AccessPackages.Should().Be(Capability.Unavailable);
    }

    [Fact]
    public void AReadScopeDoesNotShowWriteAccess()
    {
        var c = new SignInCapabilities(["RoleEligibilitySchedule.Read.Directory", "User.Read"]);
        c.EntraRead.Should().Be(Capability.Available);
        c.EntraActivation.Should().Be(Capability.Unavailable);
    }

    [Fact]
    public void EachFeatureFollowsItsOwnScope()
    {
        new SignInCapabilities(["RoleAssignmentSchedule.ReadWrite.Directory"]).EntraActivation.Should().Be(Capability.Available);
        new SignInCapabilities(["PrivilegedEligibilitySchedule.Read.AzureADGroup"]).Groups.Should().Be(Capability.Available);
        new SignInCapabilities(["EntitlementMgmt-SubjectAccess.ReadWrite"]).AccessPackages.Should().Be(Capability.Available);
        new SignInCapabilities(["EntitlementMgmt-SubjectAccess.ReadWrite"]).Groups.Should().Be(Capability.Unavailable);
    }

    [Fact]
    public void ResourceQualifiedAndDifferentlyCasedNamesMatch()
    {
        new SignInCapabilities(["https://graph.microsoft.com/roleeligibilityschedule.read.directory", "https://graph.microsoft.com/User.Read"])
            .EntraRead.Should().Be(Capability.Available);
    }
}

using Elevate.Core.Models;
using Elevate.Core.Support;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

public class RoleCaptionTests
{
    private const string Sub = "/subscriptions/11111111-0000-0000-0000-000000000001";

    private static EligibleRole Azure(string scope, string? detail, string? viaGroup = null, RoleSource source = RoleSource.Discovered) =>
        new(new RoleKey("A", "T1", new AzureResourceScope(scope, "owner")), "Owner", source, RolePolicy.ManualDefault, detail, viaGroup);

    private static ActiveAssignment Held(EligibleRole role, AssignmentSource? source) =>
        new(role.Key, "i", DateTimeOffset.UnixEpoch, null, AssignmentStatus.Active) { Source = source };

    [Fact]
    public void ScopeTypeAndSourceAreJoined()
    {
        var role = Azure(Sub, "Production · subscription");
        RoleCaption.Text(role).Should().Be("Production · Subscription · Direct");
        RoleCaption.Text(role, Held(role, new AssignmentSource(true, "Ops"))).Should().Be("Production · Subscription · via Ops");

        var entra = new EligibleRole(new RoleKey("A", "T1", new EntraDirectoryScope("ga", "/")), "Global Administrator", RoleSource.Discovered, RolePolicy.ManualDefault);
        RoleCaption.Text(entra).Should().Be("Entra ID · Tenant-wide · Direct");
    }

    [Fact]
    public void AChildScopeNamesItsSubscriptionUnlessAHeadingDoes()
    {
        var role = Azure(Sub + "/resourceGroups/RG-Networking", "RG-Networking · resource group");
        RoleCaption.Text(role, parent: "Production").Should().Be("Production / RG-Networking · Resource group · Direct");
        RoleCaption.Text(role).Should().Be("RG-Networking · Resource group · Direct");
    }

    [Fact]
    public void AnUnknownSourceIsLeftOutNeverGuessed()
    {
        var role = Azure(Sub, "Production · subscription");
        RoleCaption.Text(role, Held(role, null)).Should().Be("Production · Subscription");
        RoleCaption.Source(Azure(Sub, null, source: RoleSource.Manual), null).Should().Be("manual");
        RoleCaption.Source(Azure(Sub, null, viaGroup: "group"), null).Should().Be("via group");
    }
}

using Elevate.Core.Models;
using FluentAssertions;

namespace Elevate.Core.Tests;

public class ExpiryAlertTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    private static readonly RoleKey Key = new("i", "t", new EntraDirectoryScope("r", "/"));

    private static ActiveAssignment Assignment(AssignmentStatus status, string? id = null, double? endsInSeconds = 300) =>
        new(Key, id, Now.AddHours(-1), endsInSeconds is { } s ? Now.AddSeconds(s) : null, status);

    [Fact]
    public void IdentityPrefersTheProviderId() =>
        ExpiryAlert.Identity(Assignment(AssignmentStatus.Active, "abc")).Should().Be("abc");

    [Fact]
    public void IdentityWithoutIdsIsDeterministicAndShort()
    {
        var first = ExpiryAlert.Identity(Assignment(AssignmentStatus.Active));
        first.Should().Be(ExpiryAlert.Identity(Assignment(AssignmentStatus.Active, endsInSeconds: 900)));
        ("expired-p-" + first).Length.Should().BeLessThanOrEqualTo(64);
        var other = new ActiveAssignment(new RoleKey("j", "t", Key.Scope), null, Now, null, AssignmentStatus.Active);
        ExpiryAlert.Identity(other).Should().NotBe(first);
    }

    [Fact]
    public void StillActiveOrExtendedIsCurrent()
    {
        ExpiryAlert.IsOutdated(Assignment(AssignmentStatus.Active), Now).Should().BeFalse();
        ExpiryAlert.IsOutdated(Assignment(AssignmentStatus.Active, endsInSeconds: 7200), Now).Should().BeFalse();
    }

    [Fact]
    public void EndedGoneOrNotActiveIsOutdated()
    {
        ExpiryAlert.IsOutdated(null, Now).Should().BeTrue();
        ExpiryAlert.IsOutdated(Assignment(AssignmentStatus.Active, endsInSeconds: -1), Now).Should().BeTrue();
        ExpiryAlert.IsOutdated(Assignment(AssignmentStatus.PendingApproval), Now).Should().BeTrue();
    }
}

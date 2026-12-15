using Elevate.Core.Models;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

public class ActiveStoreTests
{
    private static readonly RoleKey Key = new("A", "T1", new AzureResourceScope("/subscriptions/p", "owner"));
    private static readonly DateTimeOffset T0 = new(2027, 1, 15, 8, 0, 0, TimeSpan.Zero);

    private static ActiveAssignment Row(string? schedule, double minutes, string? assignmentId = null, AssignmentStatus? status = null) =>
        new(Key, assignmentId ?? $"i-{schedule}", T0, T0.AddMinutes(minutes), status ?? AssignmentStatus.Active, schedule);

    [Fact]
    public void SiblingsAreKeptAndTheSameInstanceIsReplaced()
    {
        var store = new ActiveStore();
        store.Upsert(Row("direct", 42));
        store.Upsert(Row("ops", 18));
        // A refresh hands the first one over again under another instance name.
        store.Upsert(Row("direct", 42, assignmentId: "again"));

        store.Instances(Key).Should().HaveCount(2);
        store.Count.Should().Be(1);
        store.All.Should().HaveCount(2);
        // The entitlement's answer is the instance that lasts longest.
        store[Key].ScheduleId.Should().Be("direct");
    }

    [Fact]
    public void RemovingOneInstanceLeavesItsSibling()
    {
        var store = new ActiveStore();
        var direct = Row("direct", 42);
        store.Upsert(direct);
        store.Upsert(Row("ops", 18));

        store.Remove(direct.Id);

        store.Instances(Key).Should().ContainSingle().Which.ScheduleId.Should().Be("ops");
        store.Instance(direct.Id).Should().BeNull();
    }

    [Fact]
    public void InstancesWithoutAScheduleAreAmbiguousOnlyBesideASibling()
    {
        var store = new ActiveStore();
        var alone = Row(null, 42, assignmentId: "x");
        store.Upsert(alone);
        store.IsAmbiguous(alone).Should().BeFalse();

        store.Upsert(Row("ops", 18));
        store.IsAmbiguous(alone).Should().BeTrue();
        store.IsAmbiguous(store.Instances(Key)[1]).Should().BeFalse();
    }

    [Fact]
    public void ARetryReplacesItsFailureAndAReadReplacesTheEntitlement()
    {
        var store = new ActiveStore();
        store.Upsert(Row(null, 0, assignmentId: "failed", status: AssignmentStatus.Failed("boom")));
        store.Upsert(Row("direct", 42));
        store.Instances(Key).Should().ContainSingle().Which.ScheduleId.Should().Be("direct");

        store.Replace(Key, [Row("ops", 18)]);
        store.Instances(Key).Should().ContainSingle().Which.ScheduleId.Should().Be("ops");
    }
}

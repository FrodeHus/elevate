using Elevate.Core.Coordination;
using Elevate.Core.Models;
using FluentAssertions;

namespace Elevate.Core.Tests;

/// <summary>Port of the Swift <c>RoleUsageLogTests</c>.</summary>
public class RoleUsageLogTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static RoleKey Key(string n, string tenant = "t") => new("i", tenant, new EntraDirectoryScope(n, "/"));

    private static DateTimeOffset Ago(double days) => Now - TimeSpan.FromDays(days);

    private static HashSet<RoleKey> Keys(params RoleKey[] keys) => [.. keys];

    /// <summary>A log whose entry for <paramref name="k"/> was first seen <paramref name="ago"/> days before now.</summary>
    private static RoleUsageLog Log(RoleKey k, double firstSeenDaysAgo) =>
        RoleUsageLog.Empty.Observe(k.TenantKey, Keys(k), Ago(firstSeenDaysAgo));

    private static RoleUsageLog Marked(RoleKey k, params double[] daysAgo) =>
        daysAgo.Aggregate(RoleUsageLog.Empty, (l, d) => l.MarkUsed(k, true, Ago(d)));

    [Fact]
    public void ConstantsMatchTheSpec()
    {
        RoleUsageLog.UnusedAfter.Should().Be(TimeSpan.FromDays(90));
        RoleUsageLog.SuggestWindow.Should().Be(TimeSpan.FromDays(30));
        (RoleUsageLog.SuggestCount, RoleUsageLog.MaxSuggestions, RoleUsageLog.MinimumGroup).Should().Be((3, 2, 3));
    }

    [Fact]
    public void ObserveStampsFirstSeenOnce()
    {
        var a = Key("a");
        var l = RoleUsageLog.Empty.Observe(a.TenantKey, Keys(a), Now).Observe(a.TenantKey, Keys(a), Now.AddDays(5));
        l.Entry(a)!.FirstSeen.Should().Be(Now);
    }

    [Fact]
    public void ObserveIgnoresEmptyDiscovery()
    {
        var l = Log(Key("a"), 1);
        l.Observe(Key("a").TenantKey, Keys(), Now).Should().Be(l);
    }

    [Fact]
    public void ObserveDropsVanishedRoleOfThatTenantOnly()
    {
        var (a, b, x) = (Key("a"), Key("b"), Key("x", "u"));
        var l = RoleUsageLog.Empty
            .Observe(a.TenantKey, Keys(a, b), Now)
            .Observe(x.TenantKey, Keys(x), Now)
            .Observe(a.TenantKey, Keys(a), Now);
        l.Entry(b).Should().BeNull();
        l.Entry(a).Should().NotBeNull();
        l.Entry(x).Should().NotBeNull();
    }

    [Fact]
    public void ObserveKeepsDismissedEntry()
    {
        var (a, b) = (Key("a"), Key("b"));
        var l = RoleUsageLog.Empty.Observe(a.TenantKey, Keys(a, b), Now).Dismiss(b, Now).Observe(a.TenantKey, Keys(a), Now);
        l.Entry(b)!.Dismissed.Should().BeTrue();
    }

    [Fact]
    public void UnusedNeedsBothClocks()
    {
        var k = Key("a");
        Log(k, 89).IsUnused(k, Now).Should().BeFalse();
        Log(k, 90).IsUnused(k, Now).Should().BeTrue();
        Log(k, 90).MarkUsed(k, false, Ago(10)).IsUnused(k, Now).Should().BeFalse();
        Log(k, 120).MarkUsed(k, false, Ago(90)).IsUnused(k, Now).Should().BeTrue();
    }

    [Fact]
    public void UnusedIsFalseWithoutEntryAndWithFutureDates()
    {
        var k = Key("a");
        RoleUsageLog.Empty.IsUnused(k, Now).Should().BeFalse();
        Log(k, -1).IsUnused(k, Now).Should().BeFalse();
        Log(k, 120).MarkUsed(k, false, Now.AddDays(1)).IsUnused(k, Now).Should().BeFalse();
    }

    [Fact]
    public void MarkUsedKeepsNewestThreeDirect()
    {
        var k = Key("a");
        var l = Enumerable.Range(0, 4).Aggregate(RoleUsageLog.Empty, (log, i) => log.MarkUsed(k, true, Now.AddDays(i)));
        l.Entry(k)!.RecentDirect.Should().Equal(Now.AddDays(3), Now.AddDays(2), Now.AddDays(1));

        l = l.MarkUsed(k, false, Now.AddDays(9));
        l.Entry(k)!.LastUsed.Should().Be(Now.AddDays(9));
        l.Entry(k)!.RecentDirect.Should().Equal(Now.AddDays(3), Now.AddDays(2), Now.AddDays(1));
    }

    [Fact]
    public void SuggestsAfterThreeDirectWithinThirtyDays()
    {
        var k = Key("a");
        Marked(k, 29, 10, 1).SuggestionCandidates(Now).Should().Equal(k);
        Marked(k, 31, 10, 1).SuggestionCandidates(Now).Should().BeEmpty();
        Marked(k, 10, 1).SuggestionCandidates(Now).Should().BeEmpty();
        Marked(k, 29, 10, 1).Dismiss(k, Now).SuggestionCandidates(Now).Should().BeEmpty();
        Marked(k, 10, 1, -1).SuggestionCandidates(Now).Should().BeEmpty();
    }

    [Fact]
    public void CandidatesAreNewestFirst()
    {
        var l = Marked(Key("old"), 20, 15, 10);
        foreach (var d in new double[] { 9, 5, 1 })
        {
            l = l.MarkUsed(Key("new"), true, Ago(d));
        }

        l.SuggestionCandidates(Now).Should().Equal(Key("new"), Key("old"));
    }

    [Fact]
    public void EncodesAsArrayAndRoundTrips()
    {
        var l = Marked(Key("a"), 3, 2, 1);
        var json = Json.Serialize(l);
        json.Should().StartWith("[");
        Json.Deserialize<RoleUsageLog>(json).Should().Be(l);
    }
}

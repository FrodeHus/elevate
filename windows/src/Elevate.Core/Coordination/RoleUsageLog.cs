using System.Text.Json;
using System.Text.Json.Serialization;
using Elevate.Core.Models;

namespace Elevate.Core.Coordination;

/// <summary>
/// What this machine has seen of one role: when it first appeared, when it was last activated,
/// and the last few direct activations (not via a profile) that drive favourite suggestions.
/// <see cref="RecentDirect"/> is newest first, at most <see cref="RoleUsageLog.SuggestCount"/>.
/// </summary>
public sealed record RoleUsage(
    RoleKey RoleKey,
    DateTimeOffset FirstSeen,
    DateTimeOffset? LastUsed,
    IReadOnlyList<DateTimeOffset> RecentDirect,
    bool Dismissed)
{
    public bool Equals(RoleUsage? other) =>
        other is not null && RoleKey == other.RoleKey && FirstSeen == other.FirstSeen
        && LastUsed == other.LastUsed && Dismissed == other.Dismissed && RecentDirect.SequenceEqual(other.RecentDirect);

    public override int GetHashCode() => HashCode.Combine(RoleKey, FirstSeen, LastUsed, Dismissed);
}

/// <summary>
/// Local per-role usage record. Immutable: <see cref="Observe"/> runs after each discovery and
/// <see cref="MarkUsed"/> after each activation, each returning the next log, which the model
/// stores. Port of the Swift <c>RoleUsageLog</c>; serialized as a bare array so both apps read
/// the same file. Dates in the future (a clock set backwards) never count as unused or suggested.
/// </summary>
[JsonConverter(typeof(RoleUsageLogJsonConverter))]
public sealed record RoleUsageLog(IReadOnlyList<RoleUsage> Entries)
{
    public static readonly TimeSpan UnusedAfter = TimeSpan.FromDays(90);
    public static readonly TimeSpan SuggestWindow = TimeSpan.FromDays(30);
    public const int SuggestCount = 3, MaxSuggestions = 2, MinimumGroup = 3;

    public static RoleUsageLog Empty { get; } = new([]);

    public RoleUsage? Entry(RoleKey key) => Entries.FirstOrDefault(e => e.RoleKey == key);

    /// <summary>
    /// Stamps FirstSeen = now on keys not yet recorded; drops entries of <paramref name="tenant"/>
    /// that are not in <paramref name="discovered"/> unless dismissed. An empty discovery changes nothing.
    /// </summary>
    public RoleUsageLog Observe(TenantKey tenant, IReadOnlySet<RoleKey> discovered, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        if (discovered.Count == 0)
        {
            return this;
        }

        var kept = Entries.Where(e => e.RoleKey.TenantKey != tenant || discovered.Contains(e.RoleKey) || e.Dismissed).ToList();
        var known = kept.Select(e => e.RoleKey).ToHashSet();
        kept.AddRange(discovered.Where(k => !known.Contains(k)).Select(k => New(k, now)));
        return new RoleUsageLog(kept);
    }

    /// <summary>
    /// Sets LastUsed = now (creating the entry with FirstSeen = now if missing); when
    /// <paramref name="direct"/>, also pushes now onto RecentDirect, keeping the newest 3.
    /// </summary>
    public RoleUsageLog MarkUsed(RoleKey key, bool direct, DateTimeOffset now) =>
        Update(key, now, e => e with
        {
            LastUsed = now,
            RecentDirect = direct ? [.. e.RecentDirect.Prepend(now).Take(SuggestCount)] : e.RecentDirect,
        });

    /// <summary>Forgets every entry of <paramref name="tenant"/>, dismissed ones too: a removed tenant starts over.</summary>
    public RoleUsageLog RemoveTenant(TenantKey tenant) => new([.. Entries.Where(e => e.RoleKey.TenantKey != tenant)]);

    public RoleUsageLog Dismiss(RoleKey key, DateTimeOffset now) => Update(key, now, e => e with { Dismissed = true });

    /// <summary>
    /// Clock only: FirstSeen is at least 90 days before now, and LastUsed is null or at least 90
    /// days before now. No entry means false.
    /// </summary>
    public bool IsUnused(RoleKey key, DateTimeOffset now)
    {
        var e = Entry(key);
        if (e is null)
        {
            return false;
        }

        var cutoff = now - UnusedAfter;
        return e.FirstSeen <= cutoff && (e.LastUsed is null || e.LastUsed <= cutoff);
    }

    /// <summary>
    /// Keys with exactly 3 RecentDirect dates, all within 30 days before now (none after now), not
    /// dismissed; ordered by newest RecentDirect, newest first. Not capped.
    /// </summary>
    public IReadOnlyList<RoleKey> SuggestionCandidates(DateTimeOffset now)
    {
        var earliest = now - SuggestWindow;
        return
        [
            .. Entries
                .Where(e => !e.Dismissed && e.RecentDirect.Count == SuggestCount
                    && e.RecentDirect.All(d => d >= earliest && d <= now))
                .OrderByDescending(e => e.RecentDirect[0])
                .Select(e => e.RoleKey),
        ];
    }

    public bool Equals(RoleUsageLog? other) => other is not null && Entries.SequenceEqual(other.Entries);

    public override int GetHashCode() => Entries.Count;

    private static RoleUsage New(RoleKey key, DateTimeOffset now) => new(key, now, null, [], false);

    private RoleUsageLog Update(RoleKey key, DateTimeOffset now, Func<RoleUsage, RoleUsage> change)
    {
        var index = Entries.ToList().FindIndex(e => e.RoleKey == key);
        if (index < 0)
        {
            return new RoleUsageLog([.. Entries, change(New(key, now))]);
        }

        var next = Entries.ToList();
        next[index] = change(next[index]);
        return new RoleUsageLog(next);
    }
}

/// <summary>Reads and writes the log as a bare array of entries, the shape the macOS app uses.</summary>
public sealed class RoleUsageLogJsonConverter : JsonConverter<RoleUsageLog>
{
    public override RoleUsageLog Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(JsonSerializer.Deserialize<List<RoleUsage>>(ref reader, options) ?? []);

    public override void Write(Utf8JsonWriter writer, RoleUsageLog value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Entries, options);
}

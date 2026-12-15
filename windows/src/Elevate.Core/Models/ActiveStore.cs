using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Elevate.Core.Models;

/// <summary>
/// Every current assignment, several per <see cref="RoleKey"/> when the provider reports several
/// instances of one entitlement. Read as a dictionary it answers per entitlement ("is this role
/// active?") with the active instance that lasts longest; anything that acts on an assignment
/// goes through its <see cref="AssignmentId"/>.
/// </summary>
public sealed class ActiveStore : IReadOnlyDictionary<RoleKey, ActiveAssignment>
{
    private readonly Dictionary<RoleKey, List<ActiveAssignment>> _items = [];

    /// <summary>Every instance, siblings included.</summary>
    public IEnumerable<ActiveAssignment> All => _items.Values.SelectMany(l => l);

    public IEnumerable<RoleKey> Keys => _items.Keys;

    /// <summary>One per entitlement; <see cref="All"/> has every instance.</summary>
    public IEnumerable<ActiveAssignment> Values => _items.Keys.Select(k => this[k]);

    /// <summary>Entitlements, not instances.</summary>
    public int Count => _items.Count;

    public IReadOnlyList<ActiveAssignment> Instances(RoleKey key) =>
        _items.TryGetValue(key, out var list) ? list : [];

    /// <summary>The one instance with this identity; null when it is gone or two cannot be told apart.</summary>
    public ActiveAssignment? Instance(AssignmentId id)
    {
        var found = Instances(id.RoleKey).Where(a => a.Id == id).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>
    /// A deactivation names its target by schedule. Without one, a sibling on the same entitlement
    /// could be the one the service ends, so the action is withheld.
    /// </summary>
    public const string ExtendNeedsOneAssignment =
        "This role is active through more than one assignment. Deactivate the one you mean, then activate it again.";

    /// <summary>Extend ends the role's assignment before asking again; with several it cannot say which.</summary>
    public bool HasSeveralActive(RoleKey key) => Instances(key).Count(a => a.Status.Kind == AssignmentStatusKind.Active) > 1;

    public bool IsAmbiguous(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var siblings = Instances(a.RoleKey);
        return siblings.Count > 1 && (a.ScheduleId is null || siblings.Count(s => s.Id == a.Id) > 1);
    }

    public ActiveAssignment this[RoleKey key]
    {
        get => TryGetValue(key, out var a) ? a : throw new KeyNotFoundException();
        set => Upsert(value);
    }

    public bool ContainsKey(RoleKey key) => _items.ContainsKey(key);

    /// <summary>The entitlement's answer: the active instance that lasts longest, else whatever is waiting.</summary>
    public bool TryGetValue(RoleKey key, [MaybeNullWhen(false)] out ActiveAssignment value)
    {
        var all = Instances(key);
        value = all.Where(a => a.Status.Kind == AssignmentStatusKind.Active)
            .MaxBy(a => a.EndDateTime ?? DateTimeOffset.MaxValue) ?? all.FirstOrDefault();
        return value is not null;
    }

    public ActiveAssignment? GetValueOrDefault(RoleKey key) => TryGetValue(key, out var a) ? a : null;

    /// <summary>
    /// Replaces the same provider instance, else adds a sibling. A failed request gives way to the
    /// new row: a retry replaces its failure.
    /// </summary>
    public void Upsert(ActiveAssignment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (!_items.TryGetValue(a.RoleKey, out var list))
        {
            _items[a.RoleKey] = list = [];
        }

        var i = list.FindIndex(x => x.IsSameInstance(a));
        if (i >= 0)
        {
            list[i] = a;
            return;
        }

        list.RemoveAll(x => x.Status.Kind == AssignmentStatusKind.Failed);
        list.Add(a);
    }

    /// <summary>What a fresh read says about one entitlement: its instances replace the old ones.</summary>
    public void Replace(RoleKey key, IEnumerable<ActiveAssignment> assignments)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        _items.Remove(key);
        foreach (var a in assignments.Where(a => a.RoleKey == key))
        {
            Upsert(a);
        }
    }

    /// <summary>Removes every instance of the entitlement.</summary>
    public bool Remove(RoleKey key) => _items.Remove(key);

    public void Remove(AssignmentId id) => RemoveAll(a => a.Id == id);

    public void RemoveAll(Func<ActiveAssignment, bool> shouldRemove)
    {
        ArgumentNullException.ThrowIfNull(shouldRemove);
        foreach (var key in _items.Keys.ToList())
        {
            _items[key].RemoveAll(a => shouldRemove(a));
            if (_items[key].Count == 0)
            {
                _items.Remove(key);
            }
        }
    }

    public void Clear() => _items.Clear();

    public IEnumerator<KeyValuePair<RoleKey, ActiveAssignment>> GetEnumerator() =>
        _items.Keys.Select(k => new KeyValuePair<RoleKey, ActiveAssignment>(k, this[k])).ToList().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

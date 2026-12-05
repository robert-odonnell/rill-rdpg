using System.Collections;
using System.Collections.ObjectModel;

namespace Rdpg.Planning.Grammar;

// RDPG-ANALYSIS-012: callers see read-only collections. The planning passes
// use these assembly-internal gateways, each checked against the owner even
// when a pass retains a collection across finalization.
public sealed class ModelList<T> : ReadOnlyCollection<T>
{
    private readonly GrammarModel owner;

    private readonly Func<T, T>? snapshot;

    internal ModelList(GrammarModel owner, Func<T, T>? snapshot = null) : base(new List<T>())
    {
        this.owner = owner;
        this.snapshot = snapshot;
    }

    internal int FindIndex(Predicate<T> match) => ((List<T>)Items).FindIndex(match);

    internal void Add(T value)
    {
        owner.ThrowIfFinalized();
        Items.Add(snapshot is null ? value : snapshot(value));
    }

    internal void AddRange(IEnumerable<T> values)
    {
        owner.ThrowIfFinalized();
        ((List<T>)Items).AddRange(snapshot is null ? values : values.Select(snapshot));
    }

    internal void Clear()
    {
        owner.ThrowIfFinalized();
        Items.Clear();
    }

    internal void Set(int index, T value)
    {
        owner.ThrowIfFinalized();
        Items[index] = snapshot is null ? value : snapshot(value);
    }
}

public sealed class ModelSet<T> : IReadOnlyCollection<T>
{
    private readonly GrammarModel owner;
    private readonly HashSet<T> values = [];

    internal ModelSet(GrammarModel owner) => this.owner = owner;
    public int Count => values.Count;
    public bool Contains(T value) => values.Contains(value);
    public IEnumerator<T> GetEnumerator() => values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal bool Add(T value)
    {
        owner.ThrowIfFinalized();
        return values.Add(value);
    }

    internal void UnionWith(IEnumerable<T> items)
    {
        owner.ThrowIfFinalized();
        values.UnionWith(items);
    }

    internal void Clear()
    {
        owner.ThrowIfFinalized();
        values.Clear();
    }
}

public sealed class ModelMap<TKey, TValue> : ReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly GrammarModel owner;

    internal ModelMap(GrammarModel owner) : base(new Dictionary<TKey, TValue>()) => this.owner = owner;

    internal void Set(TKey key, TValue value)
    {
        owner.ThrowIfFinalized();
        Dictionary[key] = value;
    }
}

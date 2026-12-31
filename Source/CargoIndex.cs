using System;
using System.Collections.Generic;

namespace OmnivorousSlime;

// Match once by stable ID. Legacy saves have only an index. Ambiguous IDs
// are deliberately left unmatched so neither object can receive stale work.
internal sealed class CargoIndex<T> where T : class
{
    private readonly List<T> items = new();
    private readonly Dictionary<int, T> byId = new();
    private readonly HashSet<T> used = new(ReferenceEqualityComparer.Instance);

    internal CargoIndex(IEnumerable<T> source, Func<T, int> idOf)
    {
        foreach (T item in source)
        {
            items.Add(item);
            int id = idOf(item);
            if (id >= 0 && !byId.TryAdd(id, item)) byId[id] = null;
        }
    }

    internal T Take(int id, int index)
    {
        T item = id >= 0 ? byId.GetValueOrDefault(id) :
            index >= 0 && index < items.Count ? items[index] : null;
        return item != null && used.Add(item) ? item : null;
    }
    internal bool Matched(T item) => used.Contains(item);
}

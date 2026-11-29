namespace CharacterRuntime.Core;

/// <summary>Counters of one cache. A snapshot; cheap to take.</summary>
public readonly record struct CacheStatistics(long Bytes, long PeakBytes, long BudgetBytes, int Entries, long Hits, long Misses, long Evictions, long Bypassed);

/// <summary>
/// A least-recently-used cache bounded by accounted bytes (not by entry count). Not thread-safe: the owner serializes access.
/// </summary>
/// <remarks>Values are immutable shared objects: eviction only drops the cache's reference, so a caller still presenting an evicted value
/// keeps it valid. An entry larger than the whole budget is not stored (<see cref="CacheStatistics.Bypassed"/>): the caller uses it once
/// and the cache never exceeds its budget. LRU was chosen because playback revisits recent frames (loops, holds, returns to rest poses)
/// and needs no frequency bookkeeping.</remarks>
internal sealed class ByteBudgetCache<TKey, TValue>(long budgetBytes) where TKey : notnull
{
    sealed record Entry(TKey Key, TValue Value, long Cost);
    readonly Dictionary<TKey, LinkedListNode<Entry>> map = new();
    readonly LinkedList<Entry> order = new(); // first = most recently used
    long bytes, peak, hits, misses, evictions, bypassed;
    public long BudgetBytes { get; } = budgetBytes >= 0 ? budgetBytes : throw new ArgumentOutOfRangeException(nameof(budgetBytes));
    public int Count => map.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (map.TryGetValue(key, out var node))
        {
            hits++; order.Remove(node); order.AddFirst(node); value = node.Value.Value; return true;
        }
        misses++; value = default!; return false;
    }
    /// <summary>Stores <paramref name="value"/> (replacing an entry with the same key), evicting least recently used entries until it
    /// fits. Returns false when the value alone exceeds the budget and was not stored.</summary>
    public bool Add(TKey key, TValue value, long cost)
    {
        if (cost < 0) throw new ArgumentOutOfRangeException(nameof(cost));
        if (map.TryGetValue(key, out var existing)) { Remove(existing); }
        if (cost > BudgetBytes) { bypassed++; return false; }
        while (bytes + cost > BudgetBytes && order.Last is { } last) { Remove(last); evictions++; }
        var node = order.AddFirst(new Entry(key, value, cost)); map.Add(key, node);
        bytes += cost; if (bytes > peak) peak = bytes;
        return true;
    }
    void Remove(LinkedListNode<Entry> node) { order.Remove(node); map.Remove(node.Value.Key); bytes -= node.Value.Cost; }
    /// <summary>Drops every entry (counters are kept; they describe the cache's whole lifetime).</summary>
    public void Clear() { map.Clear(); order.Clear(); bytes = 0; }
    public CacheStatistics Statistics => new(bytes, peak, BudgetBytes, map.Count, hits, misses, evictions, bypassed);
}

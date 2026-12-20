namespace BrimDeck;

// A cache that keeps the entries used most lately: at most capacity of them and, counting each entry's bytes, at most budget
// bytes. An entry larger than the whole budget is not kept. Not thread-safe: each cache is used on one thread.
internal sealed class LruCache<TKey, TValue>(int capacity, long budget = long.MaxValue) where TKey : notnull
{
    private readonly Dictionary<TKey, (TValue Value, long Bytes, LinkedListNode<TKey> Node)> _entries = [];
    private readonly LinkedList<TKey> _order = [];
    private long _bytes;

    public int Count => _entries.Count;
    public long Bytes => _bytes;

    public bool TryGetValue(TKey key, out TValue value)
    {
        if (!_entries.TryGetValue(key, out var entry)) { value = default!; return false; }
        if (entry.Node != _order.First) { _order.Remove(entry.Node); _order.AddFirst(entry.Node); }
        value = entry.Value;
        return true;
    }

    public void Add(TKey key, TValue value, long bytes = 0)
    {
        if (bytes > budget) return;
        if (_entries.Remove(key, out var old)) { _order.Remove(old.Node); _bytes -= old.Bytes; }
        while ((_bytes + bytes > budget || _entries.Count >= capacity) && _order.Last is { } oldest)
        {
            _order.RemoveLast();
            if (_entries.Remove(oldest.Value, out var gone)) _bytes -= gone.Bytes;
        }
        _entries[key] = (value, bytes, _order.AddFirst(key));
        _bytes += bytes;
    }

    // Empty, with the room the entries took given back (memory release).
    public void Clear() { _entries.Clear(); _entries.TrimExcess(0); _order.Clear(); _bytes = 0; }
}

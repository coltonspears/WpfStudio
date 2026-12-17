namespace WpfStudio.Api.Streams;

/// <summary>
/// The newest entries of a live stream, at most <see cref="Capacity"/> of them: when it is full the oldest goes, and
/// <see cref="Dropped"/> counts what went, so a stream left running for hours stays within its memory.
/// </summary>
public sealed class StreamLog<T>
{
    public const int DefaultCapacity = 2000;
    private readonly T[] _items;
    private int _start;

    public StreamLog(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _items = new T[capacity];
    }

    public int Capacity => _items.Length;
    public int Count { get; private set; }
    /// <summary>Entries received in all, those that were dropped included.</summary>
    public long Total { get; private set; }
    public long Dropped => Total - Count;

    /// <summary>Adds an entry; returns the one it pushed out, if the log was full.</summary>
    public bool Add(T item, out T? removed)
    {
        Total++;
        if (Count < _items.Length)
        {
            _items[(_start + Count) % _items.Length] = item;
            Count++;
            removed = default;
            return false;
        }
        removed = _items[_start];
        _items[_start] = item;
        _start = (_start + 1) % _items.Length;
        return true;
    }

    public void Clear()
    {
        Array.Clear(_items);
        _start = 0;
        Count = 0;
        Total = 0;
    }

    /// <summary>Oldest first.</summary>
    public IEnumerable<T> Items()
    {
        for (var i = 0; i < Count; i++) yield return _items[(_start + i) % _items.Length];
    }
}

/// <summary>Which stream entries a filter box keeps: every word must appear, in any order and any case.</summary>
public static class StreamFilter
{
    public static bool Matches(string filter, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        foreach (var word in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (!fields.Any(field => field?.Contains(word, StringComparison.OrdinalIgnoreCase) == true)) return false;
        return true;
    }
}

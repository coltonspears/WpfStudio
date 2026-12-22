namespace WpfStudio.Core.Text;

/// <summary>
/// Positions with a value each, ordered and distinct, that follow the document's edits in place as
/// <see cref="DecorationOffsets.MapPoint"/> moves one: a point keeps to the text after it, and one inside removed text goes.
/// An editor holds one per inline hint of a file and every keystroke moves them all, so moving them must not allocate.
/// </summary>
public sealed class ShiftingPoints<T>
{
    private (int Position, T Value)[] _items = [];
    public int Count { get; private set; }
    public (int Position, T Value) this[int index] => index < Count ? _items[index] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Keeps the first value at each position, in position order.</summary>
    public void Set(IEnumerable<(int Position, T Value)> points)
    {
        _items = [.. points.OrderBy(point => point.Position).DistinctBy(point => point.Position)];
        Count = _items.Length;
    }

    public void Clear()
    {
        _items = [];
        Count = 0;
    }

    public void Shift(int offset, int removed, int inserted)
    {
        int kept = 0, delta = inserted - removed;
        for (var index = 0; index < Count; index++)
        {
            ref var point = ref _items[index];
            if (point.Position >= offset)
            {
                if (point.Position < offset + removed) continue;
                point.Position += delta;
            }
            if (kept != index) _items[kept] = point;
            kept++;
        }
        // Dropped values must not stay reachable from the unused tail.
        if (kept < Count) Array.Clear(_items, kept, Count - kept);
        Count = kept;
    }

    /// <summary>The index of the first point at or after <paramref name="position"/>, or <see cref="Count"/>.</summary>
    public int FirstAtOrAfter(int position)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_items[middle].Position < position) low = middle + 1; else high = middle;
        }
        return low;
    }
}

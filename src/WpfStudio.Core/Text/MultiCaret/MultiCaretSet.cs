namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>
/// One caret and the selection it drags: from <see cref="Anchor"/> to <see cref="Caret"/>, empty when they are equal.
/// <see cref="Order"/> says when it was added, so the caret added last can be taken away again.
/// </summary>
public readonly record struct MultiCaretRange(int Anchor, int Caret, int Order)
{
    public int Start => Math.Min(Anchor, Caret);
    public int End => Math.Max(Anchor, Caret);
    public int Length => End - Start;
    public bool IsEmpty => Anchor == Caret;
    public static MultiCaretRange At(int offset, int order) => new(offset, offset, order);
}

/// <summary>
/// Several carets and selections over plain offsets, kept in document order and never overlapping: carets that meet become
/// one, a caret inside or at the edge of a selection joins it, and overlapping selections merge. Selections that only touch
/// stay apart, since typing over each of them is what someone who selected both means. One of them is the primary: the
/// editor's own caret, which is what is left when the set goes back to one caret.
/// </summary>
public sealed class MultiCaretSet
{
    /// <summary>More carets than this are not added: each costs work on every keystroke.</summary>
    public const int MaximumCarets = 10_000;

    private readonly MultiCaretRange[] _ranges;

    private MultiCaretSet(MultiCaretRange[] ranges, int primaryIndex, bool matchesWholeWords)
    {
        _ranges = ranges;
        PrimaryIndex = primaryIndex;
        MatchesWholeWords = matchesWholeWords;
        int next = 0;
        foreach (var range in ranges) next = Math.Max(next, range.Order + 1);
        NextOrder = next;
    }

    /// <summary>The carets and selections, in document order.</summary>
    public IReadOnlyList<MultiCaretRange> Ranges => _ranges;
    public int Count => _ranges.Length;
    public int PrimaryIndex { get; }
    public MultiCaretRange Primary => _ranges[PrimaryIndex];
    /// <summary>An order no range has yet: the next added range takes it.</summary>
    public int NextOrder { get; }
    /// <summary>Next occurrences match whole words, case and all: the search began from a caret on a word, not from a selection.</summary>
    public bool MatchesWholeWords { get; }
    public bool IsFull => _ranges.Length >= MaximumCarets;

    /// <summary>The range added last; never the primary while there are others.</summary>
    public MultiCaretRange LastAdded
    {
        get
        {
            int best = -1;
            for (int i = 0; i < _ranges.Length; i++)
                if (i != PrimaryIndex && (best < 0 || _ranges[i].Order > _ranges[best].Order)) best = i;
            return best < 0 ? Primary : _ranges[best];
        }
    }

    public static MultiCaretSet Single(int anchor, int caret) => new([new(anchor, caret, 0)], 0, false);

    /// <summary>
    /// The set of these ranges, sorted and merged. The range with <paramref name="primaryOrder"/>, or what it merged into,
    /// is the primary; when none has it, the one added last is.
    /// </summary>
    public static MultiCaretSet Create(IEnumerable<MultiCaretRange> ranges, int primaryOrder, bool matchesWholeWords = false)
    {
        var sorted = ranges.ToArray();
        if (sorted.Length == 0) throw new ArgumentException("A set holds at least one caret.", nameof(ranges));
        Array.Sort(sorted, static (a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End));
        var merged = new List<MultiCaretRange>(sorted.Length);
        foreach (var range in sorted)
        {
            if (merged.Count > 0 && Joins(merged[^1], range)) merged[^1] = Merge(merged[^1], range, primaryOrder);
            else merged.Add(range);
        }
        int primary = merged.FindIndex(range => range.Order == primaryOrder);
        if (primary < 0)
        {
            primary = 0;
            for (int i = 1; i < merged.Count; i++) if (merged[i].Order > merged[primary].Order) primary = i;
        }
        return new([.. merged], primary, matchesWholeWords);
    }

    /// <summary>Other ranges in place of these, with the same primary.</summary>
    public MultiCaretSet With(IEnumerable<MultiCaretRange> ranges, bool? matchesWholeWords = null) => Create(ranges, Primary.Order, matchesWholeWords ?? MatchesWholeWords);

    /// <summary>Only the primary caret and its selection.</summary>
    public MultiCaretSet Collapse() => new([Primary], 0, false);

    /// <summary>Adds a range; the same set when it is full.</summary>
    public MultiCaretSet Add(MultiCaretRange range) => IsFull ? this : Create([.. _ranges, range], Primary.Order, MatchesWholeWords);

    /// <summary>
    /// A caret at <paramref name="offset"/>: removed when a caret is already there and it is not the only one, added otherwise.
    /// Removing the primary hands that role to the caret added last.
    /// </summary>
    public MultiCaretSet ToggleCaret(int offset)
    {
        int existing = Array.FindIndex(_ranges, range => range.IsEmpty && range.Caret == offset);
        if (existing < 0) return Add(MultiCaretRange.At(offset, NextOrder));
        if (_ranges.Length == 1) return this;
        var rest = _ranges.Where((_, index) => index != existing).ToArray();
        int primaryOrder = existing == PrimaryIndex ? rest.Max(range => range.Order) : Primary.Order;
        return Create(rest, primaryOrder, MatchesWholeWords);
    }

    /// <summary>Takes away the caret added last; the same set when only the primary is left.</summary>
    public MultiCaretSet RemoveLastAdded()
    {
        if (_ranges.Length == 1) return this;
        var last = LastAdded;
        return Create(_ranges.Where(range => range != last), Primary.Order, MatchesWholeWords);
    }

    /// <summary>Whether any range shares text with <c>[start, end)</c>, or has its caret strictly inside it. Touching is not overlapping.</summary>
    public bool Overlaps(int start, int end)
    {
        // Ranges are sorted and apart, so their ends are sorted too: the first that ends after start is the only candidate.
        int low = 0, high = _ranges.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_ranges[middle].End <= start) low = middle + 1; else high = middle;
        }
        return low < _ranges.Length && _ranges[low].Start < end;
    }

    private static bool Joins(MultiCaretRange first, MultiCaretRange next) =>
        next.Start < first.End || next.Start == first.Start || (first.IsEmpty || next.IsEmpty) && next.Start <= first.End;

    private static MultiCaretRange Merge(MultiCaretRange first, MultiCaretRange next, int primaryOrder)
    {
        int start = Math.Min(first.Start, next.Start), end = Math.Max(first.End, next.End);
        // The merged selection keeps the direction of the selection that had one, so Shift+arrows go on extending the same way.
        var directed = !first.IsEmpty ? first : next;
        bool backward = directed.Caret < directed.Anchor;
        int order = first.Order == primaryOrder || next.Order == primaryOrder ? primaryOrder : Math.Max(first.Order, next.Order);
        return backward ? new(end, start, order) : new(start, end, order);
    }
}

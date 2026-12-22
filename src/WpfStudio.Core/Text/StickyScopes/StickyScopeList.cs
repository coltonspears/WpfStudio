namespace WpfStudio.Core.Text.StickyScopes;

/// <summary>
/// Where the editor's lines are, for <see cref="StickyScopeList.Pin"/>. Positions are measured down from the top of the document, in
/// the view's own units, so wrapped lines, folded regions and rows drawn between lines are counted as the view draws them.
/// </summary>
public interface IStickyViewport
{
    /// <summary>The 1-based document line at a vertical position.</summary>
    int LineAt(double y);
    /// <summary>The vertical position of the bottom of a 1-based line.</summary>
    double LineBottom(int line);
}

/// <summary>Every line the same height: an editor without wrapping, folding or rows between lines. The tests' viewport.</summary>
public readonly record struct UniformViewport(double LineHeight, int LineCount) : IStickyViewport
{
    public int LineAt(double y) => Math.Clamp((int)Math.Floor(y / LineHeight) + 1, 1, Math.Max(1, LineCount));
    public double LineBottom(int line) => line * LineHeight;
}

/// <summary>
/// A block whose first line can be pinned: <paramref name="HeaderLine"/> is the line that names it (a declaration, a start tag),
/// <paramref name="EndLine"/> its last line, both 1-based. <paramref name="Parent"/> is the index of the scope around it, or -1.
/// </summary>
public readonly record struct StickyScope(int HeaderLine, int EndLine, int Parent, int Depth);

/// <summary>
/// The nested blocks of one version of a file, ordered by header line, and the question sticky scroll asks of them as the view
/// scrolls: which headers have gone above the top and still own the lines in view. Answering it looks at a handful of scopes
/// (a binary search, then a walk up the nesting), so it can run on every scroll step of a file of any size.
/// </summary>
public sealed class StickyScopeList
{
    /// <summary>The most lines the strip may pin; the setting offers 1 to this.</summary>
    public const int MaximumRows = 10;
    public const int DefaultRows = 5;
    /// <summary>Deeper nesting than this is not looked at: the strip keeps the innermost scopes anyway.</summary>
    private const int ChainLimit = 64;
    private readonly int[] _header, _end, _parent, _depth;

    public static StickyScopeList Empty { get; } = new([], [], [], [], 0);

    private StickyScopeList(int[] header, int[] end, int[] parent, int[] depth, int buildVisits)
    {
        (_header, _end, _parent, _depth) = (header, end, parent, depth);
        BuildVisits = buildVisits;
    }

    public int Count => _header.Length;
    public StickyScope this[int index] => new(_header[index], _end[index], _parent[index], _depth[index]);
    /// <summary>How many scopes building the list touched: a measure of its work that does not depend on the machine.</summary>
    public int BuildVisits { get; }
    /// <summary>How many scopes the last <see cref="Pin"/> looked at.</summary>
    public int Visits { get; private set; }

    /// <summary>
    /// Makes the list from line ranges in any order. A range of one line cannot be pinned and is left out; of ranges that share a
    /// header line, only the widest is kept, so no line is pinned twice; a range that overlaps another without nesting in it, which
    /// only broken text produces, is left out, so that the rest still nest.
    /// </summary>
    public static StickyScopeList Build(List<(int Header, int End)> ranges)
    {
        ranges.Sort((a, b) => a.Header != b.Header ? a.Header.CompareTo(b.Header) : b.End.CompareTo(a.End));
        var header = new List<int>(ranges.Count);
        var end = new List<int>(ranges.Count);
        var parent = new List<int>(ranges.Count);
        var depth = new List<int>(ranges.Count);
        var open = new Stack<int>();
        int visits = 0, lastHeader = 0;
        foreach (var (start, last) in ranges)
        {
            if (last <= start || start < 1 || start == lastHeader) continue;
            // A scope that ends on this header's line, as an if block does at "} else {", is not around it.
            while (open.Count > 0 && end[open.Peek()] <= start)
            {
                open.Pop();
                visits++;
            }
            if (open.Count > 0 && last > end[open.Peek()]) continue;
            visits++;
            header.Add(start);
            end.Add(last);
            parent.Add(open.Count > 0 ? open.Peek() : -1);
            depth.Add(open.Count);
            open.Push(header.Count - 1);
            lastHeader = start;
        }
        return new([.. header], [.. end], [.. parent], [.. depth], visits);
    }

    /// <summary>
    /// The scopes to pin when the view's top edge is at <paramref name="top"/> and each pinned line is <paramref name="rowHeight"/>
    /// tall, outermost first, written to <paramref name="rows"/>; returns how many. A scope is pinned on a row when its header line
    /// is above that row and the line under the row is still inside it. With more than <paramref name="maximum"/>, the innermost
    /// are kept. <paramref name="shift"/> is how far the last row slides up because its scope ends just under it: the next header
    /// pushes it out instead of being drawn over. Allocates nothing.
    /// </summary>
    public int Pin<TViewport>(TViewport viewport, double top, double rowHeight, int maximum, Span<int> rows, out double shift) where TViewport : IStickyViewport
    {
        shift = 0;
        Visits = 0;
        maximum = Math.Min(Math.Clamp(maximum, 1, MaximumRows), rows.Length);
        if (Count == 0 || rowHeight <= 0 || top <= 0 || maximum <= 0) return 0;
        Span<int> chain = stackalloc int[ChainLimit];
        int found = 0, parent = -1;
        while (found < ChainLimit)
        {
            int next = ChildAt(parent, viewport.LineAt(top + found * rowHeight));
            if (next < 0) break;
            chain[found++] = next;
            parent = next;
        }
        // Keeping the innermost moves them up to rows nearer the top. One whose header would then show just below the shorter strip
        // is left to be read there, and the next scope out takes its place.
        int last = found, count = Math.Min(found, maximum);
        while (last > 0 && _header[chain[last - 1]] >= viewport.LineAt(top + count * rowHeight)) count = Math.Min(--last, maximum);
        if (count == 0) return 0;
        chain.Slice(last - count, count).CopyTo(rows);
        double bottom = top + count * rowHeight, end = viewport.LineBottom(_end[rows[count - 1]]);
        if (end < bottom) shift = Math.Min(rowHeight, bottom - end);
        return count;
    }

    /// <summary>The scope directly inside <paramref name="parent"/> (-1: at the top level) whose header is above <paramref name="line"/> and that contains it; -1 if none.</summary>
    private int ChildAt(int parent, int line)
    {
        int scope = LastHeaderBefore(line);
        // Scopes are nested, so the innermost one around the line is this one or one it is inside.
        while (scope >= 0 && _end[scope] < line)
        {
            scope = _parent[scope];
            Visits++;
        }
        if (scope < 0) return -1;
        int depth = parent < 0 ? 0 : _depth[parent] + 1;
        if (_depth[scope] < depth) return -1;
        while (_depth[scope] > depth)
        {
            scope = _parent[scope];
            Visits++;
        }
        return _parent[scope] == parent ? scope : -1;
    }

    private int LastHeaderBefore(int line)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            Visits++;
            int middle = (low + high) / 2;
            if (_header[middle] < line) low = middle + 1; else high = middle;
        }
        return low - 1;
    }
}

/// <summary>Line numbers of offsets in one text, by binary search over where its lines start.</summary>
public sealed class LineStarts
{
    private readonly int[] _starts;

    public LineStarts(string text)
    {
        var starts = new List<int>(Math.Max(16, text.Length / 32)) { 0 };
        for (int index = text.IndexOf('\n'); index >= 0; index = text.IndexOf('\n', index + 1)) starts.Add(index + 1);
        _starts = [.. starts];
        Text = text;
    }

    public string Text { get; }
    public int Count => _starts.Length;

    /// <summary>The 1-based line an offset is on; a line break belongs to the line it ends.</summary>
    public int LineOf(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        int low = 0, high = _starts.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_starts[middle] <= offset) low = middle + 1; else high = middle;
        }
        return low;
    }

    /// <summary>A 1-based line's text without its line break.</summary>
    public ReadOnlySpan<char> Line(int line)
    {
        if (line < 1 || line > _starts.Length) return [];
        int start = _starts[line - 1], end = line < _starts.Length ? _starts[line] - 1 : Text.Length;
        if (end > start && Text[end - 1] == '\r') end--;
        return Text.AsSpan(start, Math.Max(0, end - start));
    }
}

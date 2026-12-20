using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>How close two renders of a view must be to count as the same look.</summary>
public sealed record SnapshotCompareOptions
{
    public static SnapshotCompareOptions Default { get; } = new();
    /// <summary>
    /// How far each of blue, green, red and alpha may move, out of 255, before a pixel counts as different. Two renders
    /// of an unchanged view on one machine are identical; the margin absorbs rounding in gradients and blending, while a
    /// colour a person would notice as changed moves a channel by far more.
    /// </summary>
    public int ChannelTolerance { get; init; } = 8;
    /// <summary>
    /// A pixel that differs but matches one of the eight pixels around it in the other picture, both ways, is an edge
    /// that anti-aliasing drew a little differently, not a change in looks, and is not counted.
    /// </summary>
    public bool AntiAliasingAllowance { get; init; } = true;
    /// <summary>Changed areas this many pixels apart or closer are reported as one region.</summary>
    public int RegionMergeDistance { get; init; } = 8;
    /// <summary>How many changed pixels still count as unchanged. Zero: any counted pixel is a change.</summary>
    public int MaxChangedPixels { get; init; }
}

public enum SnapshotDifference { Unchanged, Changed, SizeChanged }

/// <summary>A rectangle of changed pixels, in the pixels of the pictures compared. Right and Bottom are exclusive.</summary>
public readonly record struct SnapshotRegion(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>What changed between an approved picture of a view and a new render of it.</summary>
public sealed class SnapshotComparison
{
    internal SnapshotComparison(SnapshotDifference difference, int approvedWidth, int approvedHeight, int currentWidth, int currentHeight,
        long changedPixels, long totalPixels, IReadOnlyList<SnapshotRegion> regions, byte[]? mask)
    {
        Difference = difference;
        ApprovedWidth = approvedWidth;
        ApprovedHeight = approvedHeight;
        CurrentWidth = currentWidth;
        CurrentHeight = currentHeight;
        ChangedPixels = changedPixels;
        TotalPixels = totalPixels;
        Regions = regions;
        Mask = mask;
    }

    public SnapshotDifference Difference { get; }
    public bool IsUnchanged => Difference == SnapshotDifference.Unchanged;
    public int ApprovedWidth { get; }
    public int ApprovedHeight { get; }
    public int CurrentWidth { get; }
    public int CurrentHeight { get; }
    public long ChangedPixels { get; }
    public long TotalPixels { get; }
    /// <summary>Changed pixels as a percentage of all pixels; 100 when the sizes differ.</summary>
    public double ChangedPercent => TotalPixels == 0 ? 0 : ChangedPixels * 100d / TotalPixels;
    /// <summary>The changed areas, top to bottom, then left to right. Empty when the sizes differ.</summary>
    public IReadOnlyList<SnapshotRegion> Regions { get; }
    /// <summary>One byte a pixel, row by row, 1 where a pixel counted as changed; null when nothing changed, the sizes differ or the mask was not asked for.</summary>
    public byte[]? Mask { get; }

    /// <summary>The percentage as people read it: two decimals, and "less than 0.01" rather than a misleading zero.</summary>
    public string PercentText(IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        double percent = ChangedPercent;
        return percent > 0 && percent < 0.01 ? "< " + 0.01.ToString("0.00", culture) + "%" : percent.ToString("0.##", culture) + "%";
    }

    /// <summary>One line for a list: "Unchanged", "Changed: 2.41% of pixels in 3 regions", "Size changed from 960 × 640 to 800 × 600".</summary>
    public string Describe(IFormatProvider? culture = null) => Difference switch
    {
        SnapshotDifference.Unchanged => ChangedPixels == 0 ? "Unchanged" : string.Format(culture, "Unchanged (within the allowance of {0} pixels)", ChangedPixels),
        SnapshotDifference.SizeChanged => string.Format(culture, "Size changed from {0} × {1} to {2} × {3}", ApprovedWidth, ApprovedHeight, CurrentWidth, CurrentHeight),
        _ => string.Format(culture, "Changed: {0} of pixels in {1} {2}", PercentText(culture), Regions.Count, Regions.Count == 1 ? "region" : "regions"),
    };
}

/// <summary>
/// Compares two pictures of a view pixel by pixel. Works on raw buffers with no allocation per pixel: rows that are
/// byte-for-byte equal are skipped with a vectorized comparison, and only pixels that differ are looked at closely.
/// Safe to call on any thread.
/// </summary>
public static class SnapshotComparer
{
    // Optimized from the first call: a comparison runs a few times per session, never often enough for tiered compilation to reach it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static SnapshotComparison Compare(SnapshotImage approved, SnapshotImage current, SnapshotCompareOptions? options = null, bool keepMask = true)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(current);
        options ??= SnapshotCompareOptions.Default;
        if (approved.Width != current.Width || approved.Height != current.Height)
        {
            long area = Math.Max((long)approved.Width * approved.Height, (long)current.Width * current.Height);
            return new(SnapshotDifference.SizeChanged, approved.Width, approved.Height, current.Width, current.Height, area, area, [], null);
        }

        int width = current.Width, height = current.Height;
        byte[] approvedPixels = approved.Pixels, currentPixels = current.Pixels;
        int first = 0;
        while (first < height && approvedPixels.AsSpan(first * width * 4, width * 4).SequenceEqual(currentPixels.AsSpan(first * width * 4, width * 4))) first++;
        long total = (long)width * height;
        if (first == height) return new(SnapshotDifference.Unchanged, width, height, width, height, 0, total, [], null);

        // Something differs from this row on: only now is room made for the mask and the region tiles.
        var mask = new byte[width * height];
        var tiles = new TileBoxes(width, height, Math.Max(1, options.RegionMergeDistance));
        long changed = CompareRows(approvedPixels, currentPixels, width, height, first, Math.Clamp(options.ChannelTolerance, 0, 255), options.AntiAliasingAllowance, mask, tiles);

        var difference = changed <= Math.Max(0, options.MaxChangedPixels) ? SnapshotDifference.Unchanged : SnapshotDifference.Changed;
        IReadOnlyList<SnapshotRegion> regions = changed == 0 ? [] : tiles.Regions(Math.Max(0, options.RegionMergeDistance));
        return new(difference, width, height, width, height, changed, total, regions, keepMask && changed > 0 ? mask : null);
    }

    /// <summary>Compares the rows from <paramref name="from"/> down, marking changed pixels; returns how many there were.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long CompareRows(byte[] approvedPixels, byte[] currentPixels, int width, int height, int from, int tolerance, bool allowance, byte[] mask, TileBoxes tiles)
    {
        // Whole pixels as one number each: equal pixels are skipped with one comparison, and channels are read by shifting.
        ReadOnlySpan<uint> a = MemoryMarshal.Cast<byte, uint>(approvedPixels.AsSpan()), c = MemoryMarshal.Cast<byte, uint>(currentPixels.AsSpan());
        long changed = 0;
        for (int y = from; y < height; y++)
        {
            int row = y * width;
            var approvedRow = a.Slice(row, width);
            var currentRow = c.Slice(row, width);
            if (approvedRow.SequenceEqual(currentRow)) continue;
            for (int x = 0; x < width; x++)
            {
                uint before = approvedRow[x], after = currentRow[x];
                if (before == after || Close(before, after, tolerance)) continue;
                if (allowance && MatchesNeighbour(after, a, x, y, width, height, tolerance) && MatchesNeighbour(before, c, x, y, width, height, tolerance)) continue;
                changed++;
                mask[row + x] = 1;
                tiles.Add(x, y);
            }
        }
        return changed;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Close(uint first, uint second, int tolerance) =>
        Math.Abs((int)(first & 0xFF) - (int)(second & 0xFF)) <= tolerance
        && Math.Abs((int)((first >> 8) & 0xFF) - (int)((second >> 8) & 0xFF)) <= tolerance
        && Math.Abs((int)((first >> 16) & 0xFF) - (int)((second >> 16) & 0xFF)) <= tolerance
        && Math.Abs((int)(first >> 24) - (int)(second >> 24)) <= tolerance;

    /// <summary>Whether <paramref name="pixel"/> matches one of the eight pixels around (<paramref name="x"/>, <paramref name="y"/>) in <paramref name="other"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool MatchesNeighbour(uint pixel, ReadOnlySpan<uint> other, int x, int y, int width, int height, int tolerance)
    {
        int top = Math.Max(0, y - 1), bottom = Math.Min(height - 1, y + 1), left = Math.Max(0, x - 1), right = Math.Min(width - 1, x + 1);
        for (int ny = top; ny <= bottom; ny++)
        {
            var row = other.Slice(ny * width, width);
            for (int nx = left; nx <= right; nx++)
            {
                if (nx == x && ny == y) continue;
                uint neighbour = row[nx];
                if (neighbour == pixel || Close(pixel, neighbour, tolerance)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The bounds of the changed pixels in each square tile of the picture, gathered while comparing. Tiles that touch
    /// form one region; regions whose gap is within the merge distance are joined after that.
    /// </summary>
    private sealed class TileBoxes
    {
        private readonly int _size, _columns, _rows;
        private readonly int[] _left, _top, _right, _bottom;

        public TileBoxes(int width, int height, int size)
        {
            _size = size;
            _columns = (width + size - 1) / size;
            _rows = (height + size - 1) / size;
            int count = _columns * _rows;
            _left = new int[count];
            _top = new int[count];
            _right = new int[count];
            _bottom = new int[count];
            Array.Fill(_left, int.MaxValue);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(int x, int y)
        {
            int tile = y / _size * _columns + x / _size;
            if (_left[tile] == int.MaxValue)
            {
                _left[tile] = x;
                _top[tile] = y;
                _right[tile] = x + 1;
                _bottom[tile] = y + 1;
                return;
            }
            if (x < _left[tile]) _left[tile] = x;
            if (y < _top[tile]) _top[tile] = y;
            if (x + 1 > _right[tile]) _right[tile] = x + 1;
            if (y + 1 > _bottom[tile]) _bottom[tile] = y + 1;
        }

        public IReadOnlyList<SnapshotRegion> Regions(int mergeDistance)
        {
            var seen = new bool[_left.Length];
            var stack = new Stack<int>();
            var regions = new List<SnapshotRegion>();
            for (int start = 0; start < _left.Length; start++)
            {
                if (seen[start] || _left[start] == int.MaxValue) continue;
                int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int tile = stack.Pop();
                    left = Math.Min(left, _left[tile]);
                    top = Math.Min(top, _top[tile]);
                    right = Math.Max(right, _right[tile]);
                    bottom = Math.Max(bottom, _bottom[tile]);
                    int column = tile % _columns, row = tile / _columns;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nc = column + dx, nr = row + dy;
                            if (nc < 0 || nr < 0 || nc >= _columns || nr >= _rows) continue;
                            int next = nr * _columns + nc;
                            if (seen[next] || _left[next] == int.MaxValue) continue;
                            seen[next] = true;
                            stack.Push(next);
                        }
                }
                regions.Add(new(left, top, right - left, bottom - top));
            }
            return Merge(regions, mergeDistance);
        }
    }

    /// <summary>Joins regions whose gap is at most <paramref name="distance"/> pixels until none are that close, then orders them by position.</summary>
    internal static IReadOnlyList<SnapshotRegion> Merge(List<SnapshotRegion> regions, int distance)
    {
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < regions.Count && !merged; i++)
                for (int j = i + 1; j < regions.Count; j++)
                {
                    var first = regions[i];
                    var second = regions[j];
                    if (first.X - distance > second.Right || second.X - distance > first.Right
                        || first.Y - distance > second.Bottom || second.Y - distance > first.Bottom) continue;
                    int left = Math.Min(first.X, second.X), top = Math.Min(first.Y, second.Y);
                    regions[i] = new(left, top, Math.Max(first.Right, second.Right) - left, Math.Max(first.Bottom, second.Bottom) - top);
                    regions.RemoveAt(j);
                    merged = true;
                    break;
                }
        }
        regions.Sort((first, second) => first.Y != second.Y ? first.Y.CompareTo(second.Y) : first.X.CompareTo(second.X));
        return regions;
    }
}

namespace WpfStudio.Api.Load;

/// <summary>
/// Response times in a fixed number of logarithmic buckets, so a run of millions of requests takes no more memory than
/// a run of ten. Each bucket is <see cref="Growth"/> times wider than the one before, from
/// <see cref="LowestMilliseconds"/> to <see cref="HighestMilliseconds"/>; a percentile is the middle of its bucket, so
/// it is off by at most half a bucket (half a percent with the default growth). The smallest and largest values are
/// kept exactly, and no percentile is reported outside them: one sample, or many equal ones, read back exactly.
/// Not thread-safe; the recorder that owns it takes a lock.
/// </summary>
public sealed class ApiLoadHistogram
{
    public const double LowestMilliseconds = 0.1;
    public const double HighestMilliseconds = 600_000;
    /// <summary>The default bucket growth: 1 %, so a reported percentile is within 0.5 % of the true one.</summary>
    public const double DefaultGrowth = 1.01;

    private readonly double _logGrowth;
    private readonly long[] _counts;

    public ApiLoadHistogram(double growth = DefaultGrowth)
    {
        if (!(growth > 1) || growth > 2) throw new ArgumentOutOfRangeException(nameof(growth), growth, "The growth is between 1 and 2.");
        Growth = growth;
        _logGrowth = Math.Log(growth);
        // Bucket 0 holds everything under the lowest value; the last holds the highest and anything over it.
        _counts = new long[(int)Math.Ceiling(Math.Log(HighestMilliseconds / LowestMilliseconds) / _logGrowth) + 2];
    }

    public double Growth { get; }
    public int BucketCount => _counts.Length;
    public long Count { get; private set; }
    public double Sum { get; private set; }
    public double Min { get; private set; }
    public double Max { get; private set; }
    public double Mean => Count == 0 ? 0 : Sum / Count;

    public void Record(double milliseconds)
    {
        if (double.IsNaN(milliseconds) || milliseconds < 0) milliseconds = 0;
        if (Count == 0)
        {
            Min = Max = milliseconds;
        }
        else
        {
            Min = Math.Min(Min, milliseconds);
            Max = Math.Max(Max, milliseconds);
        }
        Count++;
        Sum += milliseconds;
        _counts[IndexOf(milliseconds)]++;
    }

    /// <summary>Adds another histogram's counts, as when per-request numbers are summed into the totals.</summary>
    public void Add(ApiLoadHistogram other)
    {
        if (other.Growth != Growth) throw new ArgumentException("Only histograms with the same buckets can be added.", nameof(other));
        if (other.Count == 0) return;
        if (Count == 0)
        {
            Min = other.Min;
            Max = other.Max;
        }
        else
        {
            Min = Math.Min(Min, other.Min);
            Max = Math.Max(Max, other.Max);
        }
        Count += other.Count;
        Sum += other.Sum;
        for (var i = 0; i < _counts.Length; i++) _counts[i] += other._counts[i];
    }

    /// <summary>The bucket a value falls into.</summary>
    public int IndexOf(double milliseconds)
    {
        if (!(milliseconds >= LowestMilliseconds)) return 0;
        var index = (int)Math.Floor(Math.Log(milliseconds / LowestMilliseconds) / _logGrowth) + 1;
        return Math.Clamp(index, 1, _counts.Length - 1);
    }

    /// <summary>The values a bucket holds: from its lower bound up to, not including, its upper one.</summary>
    public (double Lower, double Upper) BoundsOf(int index)
    {
        if (index <= 0) return (0, LowestMilliseconds);
        var lower = LowestMilliseconds * Math.Exp((index - 1) * _logGrowth);
        return index == _counts.Length - 1 ? (lower, double.PositiveInfinity) : (lower, LowestMilliseconds * Math.Exp(index * _logGrowth));
    }

    /// <summary>
    /// The value under which <paramref name="percentile"/> percent of the values lie (nearest rank): the 50th is the
    /// median, the 100th the slowest. 0 when nothing was recorded.
    /// </summary>
    public double ValueAt(double percentile)
    {
        if (Count == 0) return 0;
        var rank = (long)Math.Ceiling(Math.Clamp(percentile, 0, 100) / 100 * Count);
        if (rank >= Count) return Max;
        if (rank <= 1) return Min;
        long seen = 0;
        for (var i = 0; i < _counts.Length; i++)
        {
            seen += _counts[i];
            if (seen >= rank) return Math.Clamp(Representative(i), Min, Max);
        }
        return Max;
    }

    /// <summary>The middle of a bucket on the logarithmic scale, where the error to either edge is the same share.</summary>
    private double Representative(int index)
    {
        if (index == 0) return LowestMilliseconds / 2;
        var (lower, upper) = BoundsOf(index);
        return double.IsPositiveInfinity(upper) ? lower : Math.Sqrt(lower * upper);
    }
}

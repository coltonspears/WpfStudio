namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// Lists of targets or tasks cut to their slowest entries. A cut list cannot say that a name it no longer holds took no
/// time, only that it took at most the time of the slowest entry dropped; the cut keeps that time with the list.
/// </summary>
public static class BuildInsightTimings
{
    /// <summary>
    /// The slowest <paramref name="limit"/> of <paramref name="timings"/>, and the time at or under which a name may be
    /// missing from them: the slowest entry dropped now, or <paramref name="cutAt"/> of an earlier cut when that is longer.
    /// A list no longer than the limit comes back as it is, with its earlier cut. Cutting a cut list again to the same
    /// limit changes nothing.
    /// </summary>
    public static (IReadOnlyList<BuildInsightTiming> Kept, TimeSpan? CutAt) Keep(IReadOnlyList<BuildInsightTiming> timings, int limit, TimeSpan? cutAt)
    {
        if (timings.Count <= limit) return (timings, cutAt);
        var sorted = timings.OrderByDescending(timing => timing.Time).ThenBy(timing => timing.Name, StringComparer.Ordinal).ToArray();
        var dropped = sorted[limit].Time;
        return (sorted[..limit], cutAt is { } earlier && earlier > dropped ? earlier : dropped);
    }
}

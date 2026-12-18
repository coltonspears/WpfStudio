namespace WpfStudio.Core.Benchmarks;

/// <summary>What a run is compared with.</summary>
public enum BenchmarkCompareMode
{
    /// <summary>The run before it: the latest earlier run of the same project that measured any of the benchmarks it chose.</summary>
    Previous,
    /// <summary>The run the user pinned as the project's baseline.</summary>
    Baseline,
}

/// <summary>How a benchmark's time changed from the run it is compared with.</summary>
public enum BenchmarkChangeKind
{
    /// <summary>Within the threshold, or within the two runs' error intervals.</summary>
    Same,
    Slower,
    Faster,
    /// <summary>The other run did not measure it.</summary>
    New,
    /// <summary>The other run measured it and this one, which chose it, did not.</summary>
    Removed,
    /// <summary>One of the runs has no time for it: it failed there.</summary>
    Unknown,
}

/// <summary>How a benchmark's allocations changed. Any increase counts, however small: an allocation that appears is a regression on its own.</summary>
public enum BenchmarkAllocationChange { None, More, Less, Unknown }

/// <summary>One benchmark of a comparison. <paramref name="MeanChange"/> is the relative change of the mean (0.1 is 10% slower).</summary>
public sealed record BenchmarkChange(string Key, BenchmarkResult? Before, BenchmarkResult? Now, BenchmarkChangeKind Kind, double? MeanChange,
    BenchmarkAllocationChange Allocation, double? AllocatedChange)
{
    /// <summary>Slower beyond the threshold and the error intervals, or allocating more.</summary>
    public bool IsRegression => Kind == BenchmarkChangeKind.Slower || Allocation == BenchmarkAllocationChange.More;
    public BenchmarkResult Result => Now ?? Before!;
}

/// <summary>A run held against another one. <paramref name="Against"/> is null when there was nothing to compare with.</summary>
/// <param name="Threshold">The relative change below which a benchmark counts as the same, as a fraction (0.1 for 10%).</param>
public sealed record BenchmarkComparison(BenchmarkRunRecord Run, BenchmarkRunRecord? Against, BenchmarkCompareMode Mode, double Threshold, IReadOnlyList<BenchmarkChange> Changes)
{
    public int Slower => Changes.Count(change => change.Kind == BenchmarkChangeKind.Slower);
    public int Faster => Changes.Count(change => change.Kind == BenchmarkChangeKind.Faster);
    public int MoreAllocations => Changes.Count(change => change.Allocation == BenchmarkAllocationChange.More);
    public IEnumerable<BenchmarkChange> Regressions => Changes.Where(change => change.IsRegression);

    /// <summary>The change of one benchmark of the run, by its key; null when the run has no such benchmark.</summary>
    public BenchmarkChange? Of(string key) => Changes.FirstOrDefault(change => change.Key == key);
}

/// <summary>
/// Compares runs of benchmarks. A time counts as slower or faster only when its mean moved by more than the threshold AND the two
/// error intervals (mean ± error) do not overlap, so that noise BenchmarkDotNet itself measured is never reported as a change. A
/// result without an error interval counts as exact. Allocations are compared apart from times, and any increase is shown.
/// </summary>
public static class BenchmarkComparer
{
    /// <summary>The thresholds the picker offers, as fractions; the default is 10%.</summary>
    public static readonly IReadOnlyList<double> Thresholds = [0.05, 0.10, 0.20, 0.50];
    public const double DefaultThreshold = 0.10;

    /// <summary>
    /// The run <paramref name="run"/> is compared with in <paramref name="mode"/>, from <paramref name="history"/> (any order): the
    /// pinned run of its project, or the latest run of its project before it that measured one of the benchmarks it chose. Null when
    /// there is none.
    /// </summary>
    public static BenchmarkRunRecord? AgainstOf(BenchmarkRunRecord run, IEnumerable<BenchmarkRunRecord> history, BenchmarkCompareMode mode)
    {
        var same = history.Where(other => other.Id != run.Id && string.Equals(other.ProjectPath, run.ProjectPath, StringComparison.OrdinalIgnoreCase));
        if (mode == BenchmarkCompareMode.Baseline) return same.FirstOrDefault(other => other.Pinned);
        return same.Where(other => other.StartedAt < run.StartedAt && other.Results.Any(result => result.HasTime && BenchmarkFilter.MatchesAny(run.Filters, result.FilterName)))
            .MaxBy(other => other.StartedAt);
    }

    public static BenchmarkComparison Compare(BenchmarkRunRecord run, IEnumerable<BenchmarkRunRecord> history, BenchmarkCompareMode mode, double threshold) =>
        Compare(run, AgainstOf(run, history, mode), mode, threshold);

    public static BenchmarkComparison Compare(BenchmarkRunRecord run, BenchmarkRunRecord? against, BenchmarkCompareMode mode, double threshold)
    {
        var changes = new List<BenchmarkChange>();
        var before = new Dictionary<string, BenchmarkResult>(StringComparer.Ordinal);
        foreach (var result in against?.Results ?? []) before.TryAdd(result.Key, result);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var result in run.Results)
        {
            if (!seen.Add(result.Key)) continue;
            changes.Add(against is null ? new(result.Key, null, result, BenchmarkChangeKind.New, null, BenchmarkAllocationChange.None, null)
                : CompareOne(before.GetValueOrDefault(result.Key), result, threshold));
        }
        // A run that was stopped, or that failed, did not get to every benchmark it chose: those are not gone.
        if (against is not null && run.Completed)
            foreach (var result in before.Values.Where(result => !seen.Contains(result.Key) && BenchmarkFilter.MatchesAny(run.Filters, result.FilterName)))
                changes.Add(new(result.Key, result, null, BenchmarkChangeKind.Removed, null, BenchmarkAllocationChange.None, null));
        return new(run, against, mode, threshold, changes);
    }

    /// <summary>One benchmark's change from <paramref name="before"/> to <paramref name="now"/>; New when it was not measured before.</summary>
    public static BenchmarkChange CompareOne(BenchmarkResult? before, BenchmarkResult now, double threshold)
    {
        if (before is null) return new(now.Key, null, now, BenchmarkChangeKind.New, null, BenchmarkAllocationChange.None, null);
        var (allocation, allocated) = (before.AllocatedBytes, now.AllocatedBytes) switch
        {
            ({ } then, { } current) when current > then => (BenchmarkAllocationChange.More, current - then),
            ({ } then, { } current) when current < then => (BenchmarkAllocationChange.Less, current - then),
            ({ }, { }) => (BenchmarkAllocationChange.None, (double?)0),
            (null, null) => (BenchmarkAllocationChange.None, null),
            _ => (BenchmarkAllocationChange.Unknown, null),
        };
        if (before.MeanNs is not { } old || now.MeanNs is not { } mean || old <= 0)
            return new(now.Key, before, now, BenchmarkChangeKind.Unknown, null, allocation, allocated);
        var change = (mean - old) / old;
        double oldError = Math.Abs(before.ErrorNs ?? 0), error = Math.Abs(now.ErrorNs ?? 0);
        var kind = change > threshold && mean - error > old + oldError ? BenchmarkChangeKind.Slower
            : change < -threshold && mean + error < old - oldError ? BenchmarkChangeKind.Faster
            : BenchmarkChangeKind.Same;
        return new(now.Key, before, now, kind, change, allocation, allocated);
    }
}

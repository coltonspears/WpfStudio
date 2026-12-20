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

/// <summary>
/// One benchmark of a comparison. <paramref name="Key"/> is the result's <see cref="BenchmarkResult.Key"/>, followed by its job in brackets
/// when its run measured that benchmark in more than one job. <paramref name="MeanChange"/> is the relative change of the mean (0.1 is 10% slower).
/// </summary>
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

    /// <summary>The change of one benchmark of the run, by its <see cref="BenchmarkChange.Key"/>; null when the run has no such benchmark.</summary>
    public BenchmarkChange? Of(string key) => Changes.FirstOrDefault(change => change.Key == key);

    /// <summary>The change of one result of the run, in its own job; null when the run has no such result.</summary>
    public BenchmarkChange? Of(BenchmarkResult result) => Changes.FirstOrDefault(change => change.Now == result);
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

    /// <summary>
    /// Each result of <paramref name="run"/> is compared with the result of <paramref name="against"/> for the same benchmark in the same
    /// job. When neither run measured that benchmark in more than one job, the job need not match, so a Short run compares with a
    /// Default one. A run that measured a benchmark in several jobs (several [SimpleJob] attributes, or runtimes) gets a change for each.
    /// </summary>
    public static BenchmarkComparison Compare(BenchmarkRunRecord run, BenchmarkRunRecord? against, BenchmarkCompareMode mode, double threshold)
    {
        var changes = new List<BenchmarkChange>();
        var before = against?.Results ?? [];
        var matched = new bool[before.Count];
        var (jobsNow, jobsBefore) = (JobCounts(run.Results), JobCounts(before));
        var seen = new HashSet<(string Key, string Job)>();
        foreach (var result in run.Results)
        {
            if (!seen.Add((result.Key, result.Job))) continue;
            var name = NameOf(result, jobsNow);
            if (against is null)
            {
                changes.Add(new(name, null, result, BenchmarkChangeKind.New, null, BenchmarkAllocationChange.None, null));
                continue;
            }
            var index = MatchOf(result, before, matched, single: jobsNow[result.Key] == 1 && jobsBefore.GetValueOrDefault(result.Key) == 1);
            if (index >= 0) matched[index] = true;
            changes.Add(CompareOne(index >= 0 ? before[index] : null, result, threshold) with { Key = name });
        }
        // A run that was stopped, or that failed, did not get to every benchmark it chose: those are not gone.
        if (against is not null && run.Completed)
        {
            var gone = new HashSet<(string Key, string Job)>();
            for (var i = 0; i < before.Count; i++)
                if (!matched[i] && BenchmarkFilter.MatchesAny(run.Filters, before[i].FilterName) && gone.Add((before[i].Key, before[i].Job)))
                    changes.Add(new(NameOf(before[i], jobsBefore), before[i], null, BenchmarkChangeKind.Removed, null, BenchmarkAllocationChange.None, null));
        }
        return new(run, against, mode, threshold, changes);
    }

    /// <summary>How many jobs each benchmark was measured in.</summary>
    private static Dictionary<string, int> JobCounts(IEnumerable<BenchmarkResult> results) =>
        results.DistinctBy(result => (result.Key, result.Job)).CountBy(result => result.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

    private static string NameOf(BenchmarkResult result, Dictionary<string, int> jobs) =>
        jobs.GetValueOrDefault(result.Key) > 1 ? $"{result.Key} [{result.Job}]" : result.Key;

    /// <summary>The earlier result <paramref name="now"/> is compared with: the same benchmark in the same job, or with <paramref name="single"/> in any job; -1 for none.</summary>
    private static int MatchOf(BenchmarkResult now, IReadOnlyList<BenchmarkResult> before, bool[] matched, bool single)
    {
        var any = -1;
        for (var i = 0; i < before.Count; i++)
        {
            if (matched[i] || before[i].Key != now.Key) continue;
            if (before[i].Job == now.Job) return i;
            if (any < 0) any = i;
        }
        return single ? any : -1;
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

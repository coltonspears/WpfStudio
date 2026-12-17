namespace WpfStudio.Core.Build.Insights;

/// <summary>A timed build next to an earlier one: the totals, and the projects and targets whose time changed most.</summary>
public static class BuildInsightCompare
{
    /// <summary>Most projects and most targets listed as changed.</summary>
    public const int MaxChanges = 5;
    /// <summary>A change smaller than this is measurement noise, not a change.</summary>
    public static readonly TimeSpan MinimumChange = TimeSpan.FromMilliseconds(100);

    public static BuildInsightComparison Compare(BuildInsightReport previous, BuildInsightReport current)
    {
        if (!previous.HasTimings || !current.HasTimings) return new(previous, previous.Total, current.Total, [], []);
        // Both runs cut as history keeps them, so the report right after a build and the same report reopened from
        // history compare alike, and a run that keeps more targets is not compared with one that keeps fewer.
        var (before, beforeCut) = BuildInsightTimings.Keep(previous.Targets, BuildInsightHistory.StoredTimings, previous.TargetsCutAt);
        var (now, nowCut) = BuildInsightTimings.Keep(current.Targets, BuildInsightHistory.StoredTimings, current.TargetsCutAt);
        return new(previous, previous.Total, current.Total,
            Changes(previous.Projects.Select(project => (project.Path, project.Name, project.Time)), current.Projects.Select(project => (project.Path, project.Name, project.Time)), null, null, StringComparer.OrdinalIgnoreCase),
            Changes(before.Select(target => (target.Name, target.Name, target.Time)), now.Select(target => (target.Name, target.Name, target.Time)), beforeCut, nowCut, StringComparer.Ordinal));
    }

    /// <summary>
    /// Matched by key (a project's path, a target's name). Something missing from a complete list took no time in that
    /// run: a target the earlier run never needed shows its whole time as the change. Something missing from a cut list
    /// took at most the cut's time, so only the least change that leaves is counted. A run without timings lists no changes.
    /// </summary>
    private static BuildInsightChange[] Changes(IEnumerable<(string Key, string Name, TimeSpan Time)> before, IEnumerable<(string Key, string Name, TimeSpan Time)> now,
        TimeSpan? beforeCut, TimeSpan? nowCut, StringComparer comparer)
    {
        var then = before.GroupBy(item => item.Key, comparer).ToDictionary(group => group.Key, group => (group.First().Name, Time: group.Aggregate(TimeSpan.Zero, (sum, item) => sum + item.Time)), comparer);
        var current = now.GroupBy(item => item.Key, comparer).ToDictionary(group => group.Key, group => (group.First().Name, Time: group.Aggregate(TimeSpan.Zero, (sum, item) => sum + item.Time)), comparer);
        return [.. then.Keys.Union(current.Keys, comparer)
            .Select(key =>
            {
                var hadBefore = then.TryGetValue(key, out var earlier);
                var hasNow = current.TryGetValue(key, out var later);
                return new BuildInsightChange(hasNow ? later.Name : earlier.Name,
                    hadBefore ? earlier.Time : beforeCut ?? TimeSpan.Zero, hasNow ? later.Time : nowCut ?? TimeSpan.Zero,
                    BeforeAtMost: !hadBefore && beforeCut is not null, NowAtMost: !hasNow && nowCut is not null);
            })
            .Where(change => change.Difference.Duration() >= MinimumChange)
            .OrderByDescending(change => change.Difference.Duration()).ThenBy(change => change.Name, StringComparer.Ordinal)
            .Take(MaxChanges)];
    }
}

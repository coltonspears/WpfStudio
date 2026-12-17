namespace WpfStudio.Core.Build.Insights;

/// <summary>A timed build next to an earlier one: the totals, and the projects and targets whose time changed most.</summary>
public static class BuildInsightCompare
{
    /// <summary>Most projects and most targets listed as changed.</summary>
    public const int MaxChanges = 5;
    /// <summary>A change smaller than this is measurement noise, not a change.</summary>
    public static readonly TimeSpan MinimumChange = TimeSpan.FromMilliseconds(100);

    public static BuildInsightComparison Compare(BuildInsightReport previous, BuildInsightReport current) => !previous.HasTimings || !current.HasTimings
        ? new(previous, previous.Total, current.Total, [], [])
        : new(previous, previous.Total, current.Total,
        Changes(previous.Projects.Select(project => (project.Path, project.Name, project.Time)), current.Projects.Select(project => (project.Path, project.Name, project.Time)), StringComparer.OrdinalIgnoreCase),
        Changes(previous.Targets.Select(target => (target.Name, target.Name, target.Time)), current.Targets.Select(target => (target.Name, target.Name, target.Time)), StringComparer.Ordinal));

    /// <summary>
    /// Matched by key (a project's path, a target's name). Something in only one run counts as no time in the other: a
    /// target the earlier run never needed shows its whole time as the change. A run without timings lists no changes.
    /// </summary>
    private static BuildInsightChange[] Changes(IEnumerable<(string Key, string Name, TimeSpan Time)> before, IEnumerable<(string Key, string Name, TimeSpan Time)> now, StringComparer comparer)
    {
        var then = before.GroupBy(item => item.Key, comparer).ToDictionary(group => group.Key, group => (group.First().Name, Time: group.Aggregate(TimeSpan.Zero, (sum, item) => sum + item.Time)), comparer);
        var current = now.GroupBy(item => item.Key, comparer).ToDictionary(group => group.Key, group => (group.First().Name, Time: group.Aggregate(TimeSpan.Zero, (sum, item) => sum + item.Time)), comparer);
        return [.. then.Keys.Union(current.Keys, comparer)
            .Select(key => new BuildInsightChange(current.TryGetValue(key, out var after) ? after.Name : then[key].Name,
                then.TryGetValue(key, out var earlier) ? earlier.Time : TimeSpan.Zero, current.TryGetValue(key, out var later) ? later.Time : TimeSpan.Zero))
            .Where(change => change.Difference.Duration() >= MinimumChange)
            .OrderByDescending(change => change.Difference.Duration()).ThenBy(change => change.Name, StringComparer.Ordinal)
            .Take(MaxChanges)];
    }
}

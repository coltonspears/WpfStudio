using System.Text.RegularExpressions;

namespace WpfStudio.Core.AppLogs;

/// <summary>Which entries to show. Every part left null keeps every entry.</summary>
public sealed record AppLogQuery
{
    /// <summary>The levels to keep; null keeps all.</summary>
    public IReadOnlySet<AppLogLevel>? Levels { get; init; }
    /// <summary>A category, or the start of one up to a dot: "MyApp.Orders" keeps "MyApp.Orders" and "MyApp.Orders.Checkout".</summary>
    public string? Category { get; init; }
    /// <summary>Text the message, the exception, the category or a property value contains, without regard to case; a .NET pattern with <see cref="IsRegex"/>.</summary>
    public string? Text { get; init; }
    public bool IsRegex { get; init; }
    public DateTimeOffset? Since { get; init; }
    public DateTimeOffset? Until { get; init; }
    /// <summary>Only the entries of this group of repeated messages (<see cref="AppLogTemplate.GroupKey"/>).</summary>
    public string? GroupKey { get; init; }
    /// <summary>How long the pattern may take on one entry; an entry that takes longer counts as not matching.</summary>
    public TimeSpan RegexTimeout { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Whether the search has to read entries in full: for their text or their group.</summary>
    public bool ReadsEntries => !string.IsNullOrEmpty(Text) || GroupKey is not null;

    /// <summary>Every level from <paramref name="level"/> up.</summary>
    public static IReadOnlySet<AppLogLevel> From(AppLogLevel level) => AppLogLevels.All.Where(each => each >= level).ToHashSet();
}

/// <summary>The positions of the entries a query keeps, in file order, and how many of each level the other filters keep.</summary>
/// <param name="LevelCounts">Per <see cref="AppLogLevel"/>: the entries every filter but the levels keeps, for the level chips.</param>
/// <param name="TimedOut">Entries the pattern took too long on; they count as not matching.</param>
public sealed record AppLogMatches(IReadOnlyList<int> Positions, IReadOnlyList<int> LevelCounts, int TimedOut);

/// <summary>Repeated messages: one template, or one message with its numbers and values masked.</summary>
/// <param name="Level">The highest level among the group's entries.</param>
/// <param name="Sample">The position of the group's newest entry.</param>
public sealed record AppLogGroup(string Key, AppLogLevel Level, int Count, DateTimeOffset? First, DateTimeOffset? Last, int Sample);

/// <summary>Filtering the entries of an index, and grouping repeated messages.</summary>
public static class AppLogSearch
{
    /// <summary>The most distinct groups counted; messages past them are counted under one "other" group.</summary>
    public const int MaxGroupKeys = 20_000;
    public const string OtherGroupKey = "(other messages)";

    /// <summary>Why a pattern cannot be used, in a sentence; null when it can.</summary>
    public static string? PatternProblem(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return null;
        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return null;
        }
        catch (ArgumentException ex)
        {
            return "The pattern is not valid: " + ex.Message;
        }
    }

    /// <summary>
    /// The entries in [<paramref name="from"/>, <paramref name="to"/>) the query keeps. Time, level and category are decided from the
    /// index; text and group read the entries that are left, in file order.
    /// </summary>
    /// <exception cref="ArgumentException">The query's pattern is not valid.</exception>
    public static AppLogMatches Run(AppLogIndex index, AppLogQuery query, int from = 0, int to = int.MaxValue, CancellationToken cancellationToken = default)
    {
        to = Math.Min(to, index.Count);
        from = Math.Clamp(from, 0, to);
        bool[]? categories = null;
        if (!string.IsNullOrEmpty(query.Category))
        {
            var names = index.Categories();
            categories = new bool[names.Count == 0 ? 0 : names.Max(pair => index.CategoryId(pair.Name)) + 1];
            foreach (var (name, _) in names) if (CategoryMatches(name, query.Category)) categories[index.CategoryId(name)] = true;
        }
        long since = query.Since?.UtcTicks ?? long.MinValue, until = query.Until?.UtcTicks ?? long.MaxValue;
        bool timed = query.Since is not null || query.Until is not null;
        var candidates = new List<int>();
        for (int position = from; position < to; position++)
        {
            if ((position & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            var row = index[position];
            if (categories is not null && (row.Category < 0 || row.Category >= categories.Length || !categories[row.Category])) continue;
            if (timed && (!row.HasTime || row.UtcTicks < since || row.UtcTicks > until)) continue;
            candidates.Add(position);
        }
        int timedOut = 0;
        if (query.ReadsEntries)
        {
            var text = Matcher(query);
            var kept = new List<int>();
            foreach (var entry in index.Read(candidates, cancellationToken))
            {
                if (query.GroupKey is not null && AppLogTemplate.GroupKey(entry) != query.GroupKey) continue;
                if (text is not null)
                {
                    try
                    {
                        if (!text(entry)) continue;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        timedOut++;
                        continue;
                    }
                }
                kept.Add(entry.Index);
            }
            candidates = kept;
        }
        var counts = new int[AppLogLevels.All.Count];
        var positions = new List<int>(candidates.Count);
        foreach (int position in candidates)
        {
            var level = index[position].Level;
            counts[(int)level]++;
            if (query.Levels is null || query.Levels.Contains(level)) positions.Add(position);
        }
        return new(positions, counts, timedOut);
    }

    /// <summary>Whether a category is the one asked for, or below it up to a dot.</summary>
    public static bool CategoryMatches(string? name, string wanted) =>
        name is not null && (name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || name.Length > wanted.Length && name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase) && name[wanted.Length] == '.');

    private static Func<AppLogEntry, bool>? Matcher(AppLogQuery query)
    {
        if (string.IsNullOrEmpty(query.Text)) return null;
        if (query.IsRegex)
        {
            var regex = new Regex(query.Text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, query.RegexTimeout);
            return entry => Fields(entry).Any(regex.IsMatch);
        }
        string wanted = query.Text;
        return entry => Fields(entry).Any(field => field.Contains(wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> Fields(AppLogEntry entry)
    {
        yield return entry.Message;
        if (entry.Exception is { } exception) yield return exception;
        if (entry.Category is { } category) yield return category;
        foreach (var property in entry.Properties) yield return property.Value;
    }

    /// <summary>
    /// The repeated messages among <paramref name="entries"/>, most frequent first, at most <paramref name="most"/>. A group is
    /// keyed by its template, or by its first line with numbers and values masked.
    /// </summary>
    public static IReadOnlyList<AppLogGroup> Group(IEnumerable<AppLogEntry> entries, int most = 200, CancellationToken cancellationToken = default)
    {
        var groups = new Dictionary<string, GroupTally>(StringComparer.Ordinal);
        int seen = 0;
        foreach (var entry in entries)
        {
            if ((++seen & 0xFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            string key = AppLogTemplate.GroupKey(entry);
            if (!groups.TryGetValue(key, out var tally))
            {
                if (groups.Count >= MaxGroupKeys) key = OtherGroupKey;
                if (!groups.TryGetValue(key, out tally)) groups[key] = tally = new();
            }
            tally.Add(entry);
        }
        return [.. groups.OrderByDescending(pair => pair.Value.Count).ThenBy(pair => pair.Value.FirstIndex).Take(Math.Max(1, most))
            .Select(pair => new AppLogGroup(pair.Key, pair.Value.Level, pair.Value.Count, pair.Value.First, pair.Value.Last, pair.Value.Sample))];
    }

    private sealed class GroupTally
    {
        public int Count, FirstIndex = -1, Sample;
        public AppLogLevel Level;
        public DateTimeOffset? First, Last;

        public void Add(AppLogEntry entry)
        {
            if (Count++ == 0)
            {
                FirstIndex = entry.Index;
                Level = entry.Level;
            }
            else if (entry.Level > Level) Level = entry.Level;
            Sample = entry.Index;
            if (entry.Time is { } time)
            {
                if (First is null || time < First) First = time;
                if (Last is null || time > Last) Last = time;
            }
        }
    }
}

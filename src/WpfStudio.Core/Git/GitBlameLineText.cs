using System.Globalization;

namespace WpfStudio.Core.Git;

/// <summary>Consecutive lines last changed by the same commit, 1-based and inclusive.</summary>
public sealed record GitBlameLineRun(int FirstLine, int LastLine, BlameLine Commit);

/// <summary>
/// What the editor says about who last changed a line: the note at the end of the caret's line, the text at the start of each
/// run in the blame margin, and how old each line's commit is compared with the rest of the file. Pure, so it is tested with a
/// fixed clock and time zone.
/// </summary>
public static class GitBlameLineText
{
    public const string NotCommitted = "Not committed yet";
    /// <summary>How many shades the margin's age bar has; 0 is the newest.</summary>
    public const int AgeSteps = 6;
    /// <summary>Above either limit the margin is not offered; the current line's note still is.</summary>
    public const int MarginMaximumLines = 50_000;
    public const long MarginMaximumLength = 2L * 1024 * 1024;
    /// <summary>The margin's author column, in characters; longer names end with an ellipsis.</summary>
    public const int AuthorWidth = 12;

    public static bool AllowsMargin(long textLength, int lineCount) => textLength <= MarginMaximumLength && lineCount <= MarginMaximumLines;

    /// <summary>The note after the caret's line, such as "Ada Lovelace, 3 days ago · Fix the parser".</summary>
    public static string Note(BlameLine line, DateTimeOffset now)
    {
        if (line.IsUncommitted) return NotCommitted;
        var who = $"{(line.Author.Length > 0 ? line.Author : line.ShortCommit)}, {BlameLine.Relative(line.Time, now)}";
        return line.Summary.Length > 0 ? $"{who} · {line.Summary}" : who;
    }

    /// <summary>The margin's text on the first line of a run: the author, elided to a fixed width, and the date in <paramref name="zone"/>.</summary>
    public static string MarginText(BlameLine line, TimeZoneInfo zone)
    {
        if (line.IsUncommitted) return NotCommitted;
        var author = line.Author.Length > 0 ? line.Author : line.ShortCommit;
        author = author.Length > AuthorWidth ? author[..(AuthorWidth - 1)] + "…" : author.PadRight(AuthorWidth);
        return $"{author}  {ShortDate(line.Time, zone)}";
    }

    /// <summary>The same width for every date, in any culture: 2026-12-17.</summary>
    public static string ShortDate(DateTimeOffset time, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(time, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="line"/> (1-based) starts a run: the first line, or one whose commit differs from the line above.</summary>
    public static bool StartsRun(IReadOnlyList<BlameLine> blame, int line) =>
        line >= 1 && line <= blame.Count && (line == 1 || !string.Equals(blame[line - 2].Commit, blame[line - 1].Commit, StringComparison.Ordinal));

    public static IReadOnlyList<GitBlameLineRun> Runs(IReadOnlyList<BlameLine> blame)
    {
        var runs = new List<GitBlameLineRun>();
        var first = 1;
        for (var line = 2; line <= blame.Count + 1; line++)
        {
            if (line <= blame.Count && !StartsRun(blame, line)) continue;
            runs.Add(new(first, line - 1, blame[first - 1]));
            first = line;
        }
        return runs;
    }

    /// <summary>
    /// For each line (index 0 is line 1), how old its commit is among the file's commits, from 0 (the newest) to
    /// <see cref="AgeSteps"/> - 1 (the oldest). Ranked by time rather than spread over the time span, so one ancient commit
    /// does not put every other line in the newest shade. Lines not committed yet count as the newest.
    /// </summary>
    public static int[] AgeBuckets(IReadOnlyList<BlameLine> blame)
    {
        var commits = blame.Where(line => !line.IsUncommitted).DistinctBy(line => line.Commit, StringComparer.Ordinal)
            .OrderByDescending(line => line.Time).ThenBy(line => line.Commit, StringComparer.Ordinal).Select(line => line.Commit).ToArray();
        var bucket = new Dictionary<string, int>(commits.Length, StringComparer.Ordinal);
        for (var rank = 0; rank < commits.Length; rank++)
            bucket[commits[rank]] = commits.Length == 1 ? 0 : (int)Math.Round(rank * (AgeSteps - 1.0) / (commits.Length - 1), MidpointRounding.AwayFromZero);
        var buckets = new int[blame.Count];
        for (var index = 0; index < blame.Count; index++) buckets[index] = bucket.GetValueOrDefault(blame[index].Commit);
        return buckets;
    }
}

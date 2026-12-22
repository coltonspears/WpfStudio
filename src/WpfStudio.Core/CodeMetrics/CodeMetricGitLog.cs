using System.Globalization;
using System.Text;

namespace WpfStudio.Core.CodeMetrics;

/// <summary>The periods the Hotspots tab counts changes over.</summary>
public enum CodeMetricPeriod { ThreeMonths, SixMonths, TwelveMonths, AllTime }

/// <summary>How often one file was committed in the period, and the time of the newest of those commits (Unix seconds, UTC).</summary>
public readonly record struct CodeMetricFileChanges(int Commits, long LastChanged);

/// <summary>Commit counts per file of a repository, keyed by the path Git prints: relative to the repository's root, with forward slashes.</summary>
public sealed class CodeMetricChangeHistory
{
    private readonly Dictionary<string, CodeMetricFileChanges> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Commits read in the period, merges left out.</summary>
    public int Commits { get; internal set; }
    public IReadOnlyDictionary<string, CodeMetricFileChanges> Files => _files;

    internal void Count(string path, long time)
    {
        _files[path] = _files.TryGetValue(path, out var known) ? new(known.Commits + 1, Math.Max(known.LastChanged, time)) : new(1, time);
    }

    /// <summary>The changes of the file at <paramref name="path"/>, a full path inside <paramref name="repositoryRoot"/>; none for a file outside it.</summary>
    public CodeMetricFileChanges Find(string repositoryRoot, string path)
    {
        var relative = Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/');
        if (relative == "." || relative.StartsWith("../", StringComparison.Ordinal) || relative == ".." || Path.IsPathRooted(relative)) return default;
        return _files.GetValueOrDefault(relative);
    }
}

/// <summary>
/// Reads the change history the Hotspots tab ranks by, from ONE <c>git log</c> over the period for the whole repository (not one
/// call per file). <c>-z</c> keeps every file name as Git stores it, so names with spaces, quotes or letters outside ASCII are not
/// quoted or escaped. Merges are left out, as they repeat their branches' changes. Renames are not followed: a renamed file's
/// history starts again at the new name.
/// </summary>
public static class CodeMetricGitLog
{
    private const char CommitMark = '\u001e', FieldMark = '\u001f';

    /// <summary>The start of <paramref name="period"/> before <paramref name="now"/>; null for all time.</summary>
    public static DateTimeOffset? Since(CodeMetricPeriod period, DateTimeOffset now) => period switch
    {
        CodeMetricPeriod.ThreeMonths => now.AddMonths(-3),
        CodeMetricPeriod.SixMonths => now.AddMonths(-6),
        CodeMetricPeriod.TwelveMonths => now.AddMonths(-12),
        _ => null
    };

    /// <summary>The arguments after <c>git</c>: each commit as a mark, its id and its committer time, then the files it changed.</summary>
    public static IReadOnlyList<string> Arguments(DateTimeOffset? since)
    {
        List<string> arguments = ["log", "--no-merges", "--name-only", "-z", "--no-color", "--format=%x1e%H%x1f%ct"];
        if (since is { } start) arguments.Add("--since=" + start.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture));
        return arguments;
    }

    /// <summary>Parses the whole output of <see cref="Arguments"/>. Commits older than <paramref name="since"/> are not counted.</summary>
    public static CodeMetricChangeHistory Parse(string output, DateTimeOffset? since = null)
    {
        var parser = new Parser(since);
        parser.Feed(output);
        return parser.Finish();
    }

    /// <summary>As <see cref="Parse"/>, reading as Git writes, so a long history is never held as one string.</summary>
    public static async Task<CodeMetricChangeHistory> ReadAsync(TextReader reader, DateTimeOffset? since, CancellationToken token)
    {
        var parser = new Parser(since);
        var buffer = new char[16 * 1024];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0) parser.Feed(buffer.AsSpan(0, count));
        return parser.Finish();
    }

    /// <summary>Splits the output at NUL: a part that starts with the commit mark is a commit, any other is a file the last commit changed.</summary>
    private sealed class Parser(DateTimeOffset? since)
    {
        private readonly CodeMetricChangeHistory _history = new();
        private readonly StringBuilder _part = new();
        private readonly long _since = since?.ToUnixTimeSeconds() ?? long.MinValue;
        private bool _afterCommit;
        /// <summary>The current commit's time, or null while its files are not counted.</summary>
        private long? _time;

        public void Feed(ReadOnlySpan<char> text)
        {
            while (!text.IsEmpty)
            {
                int end = text.IndexOf('\0');
                if (end < 0)
                {
                    _part.Append(text);
                    return;
                }
                _part.Append(text[..end]);
                Accept(_part.ToString());
                _part.Clear();
                text = text[(end + 1)..];
            }
        }

        public CodeMetricChangeHistory Finish()
        {
            if (_part.Length > 0)
            {
                Accept(_part.ToString());
                _part.Clear();
            }
            return _history;
        }

        private void Accept(string part)
        {
            // Git ends a commit's own line with a newline before its first file.
            if (_afterCommit && part.StartsWith('\n')) part = part[1..];
            _afterCommit = false;
            if (part.Length == 0) return;
            if (part[0] == CommitMark)
            {
                _afterCommit = true;
                var fields = part[1..].Split(FieldMark);
                _time = fields.Length == 2 && long.TryParse(fields[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var time) && time >= _since ? time : null;
                if (_time is not null) _history.Commits++;
                return;
            }
            if (_time is { } when) _history.Count(part, when);
        }
    }
}

/// <summary>A member or type ranked by how complex it is times how often its file changed.</summary>
public sealed record CodeMetricHotspot(CodeMetricNode Node, int Changes, long LastChanged, long Score)
{
    /// <summary>The day of the last change in <paramref name="zone"/>, as yyyy-MM-dd.</summary>
    public string LastChangedText(TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(LastChanged), zone).ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);
}

public static class CodeMetricHotspots
{
    /// <summary>The longest list shown: past this, nobody reads on.</summary>
    public const int Limit = 1000;

    /// <summary>
    /// The rows at <paramref name="level"/> under <paramref name="projects"/> whose file changed in the history, by score
    /// (complexity × commits to the file), then complexity, then changes. Rows with a score of 0 are not hotspots and are left
    /// out. A partial type is counted by the file of its first declaration.
    /// </summary>
    public static IReadOnlyList<CodeMetricHotspot> Rank(IEnumerable<CodeMetricNode> projects, CodeMetricLevel level, CodeMetricChangeHistory history,
        string repositoryRoot, int limit = Limit)
    {
        var ranked = new List<CodeMetricHotspot>();
        foreach (var node in projects.SelectMany(project => project.DescendantsAndSelf()).Where(node => node.Level == level && node.Path is not null))
        {
            var changes = history.Find(repositoryRoot, node.Path!);
            long score = (long)node.CyclomaticComplexity * changes.Commits;
            if (score > 0) ranked.Add(new(node, changes.Commits, changes.LastChanged, score));
        }
        return [.. ranked.OrderByDescending(hotspot => hotspot.Score).ThenByDescending(hotspot => hotspot.Node.CyclomaticComplexity)
            .ThenByDescending(hotspot => hotspot.Changes).ThenBy(hotspot => hotspot.Node.Name, StringComparer.Ordinal)
            .ThenBy(hotspot => hotspot.Node.Path, StringComparer.OrdinalIgnoreCase).ThenBy(hotspot => hotspot.Node.Line).Take(limit)];
    }
}

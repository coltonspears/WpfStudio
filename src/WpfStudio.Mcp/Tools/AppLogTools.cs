using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.Mcp.Tools;

/// <summary>A project's log files as the IDE found them.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="SolutionFolder">The folder of the open solution: any file under it may be read as well.</param>
/// <param name="ThisRunStarted">When WpfStudio last started the project's app in this session; null when it has not.</param>
public sealed record AppLogSources(string Project, string? SolutionFolder, AppLogDiscoveryResult Found, DateTimeOffset? ThisRunStarted);

/// <summary>What the log tools need from the IDE. Every member may be called from any thread.</summary>
public interface IAppLogHost
{
    /// <summary>The log files of a project, found as Debug › App logs… finds them; <paramref name="project"/> null for the startup project.</summary>
    /// <exception cref="InvalidOperationException">Nothing is open, or no project has that name; the message says which.</exception>
    Task<AppLogSources> FindLogsAsync(string? project, CancellationToken cancellationToken);
}

/// <param name="LastWrite">Local time.</param>
public sealed record AppLogFileRow(string Path, long Size, string LastWrite);

/// <param name="Name">The file's name, or the rolling set's with * where the date or number goes.</param>
/// <param name="Origin">Where the IDE found it: build output, a logs folder, a Serilog or NLog setting, the app's data folder.</param>
/// <param name="Files">Newest first.</param>
/// <param name="WrittenThisRun">Written to since WpfStudio last started the app.</param>
public sealed record AppLogSetRow(string Name, string Folder, string Origin, long Size, string LastWrite, IReadOnlyList<AppLogFileRow> Files, int? MoreFiles = null, bool? WrittenThisRun = null);

public sealed record AppLogList(string Project, IReadOnlyList<AppLogSetRow> Sets, string? ThisRunStarted = null, string? Note = null);

/// <param name="Line">1-based line of the file the entry starts on.</param>
/// <param name="Time">As the file wrote it, with its offset when it wrote one.</param>
public sealed record AppLogEntryRow(int Line, string Level, string Message, string? Time = null, string? Category = null, string? Exception = null, IReadOnlyDictionary<string, string>? Properties = null);

/// <param name="Message">The template, or the message with its numbers and values masked.</param>
public sealed record AppLogGroupRow(string Message, string Level, int Count, string? First = null, string? Last = null);

/// <param name="Entries">Every entry read from the file.</param>
/// <param name="Matched">The entries the filters keep, of which <paramref name="Items"/> are the newest.</param>
/// <param name="Levels">How many of the matched entries each level has.</param>
/// <param name="Truncated">Something was left out: older matches, long text, or the start of a very large file; <paramref name="Note"/> says what.</param>
public sealed record AppLogReadResult(string Path, string Format, int Entries, int Matched, IReadOnlyDictionary<string, int> Levels, bool Truncated,
    IReadOnlyList<AppLogEntryRow>? Items = null, IReadOnlyList<AppLogGroupRow>? Groups = null, string? Note = null);

/// <summary>Finding the app's log files and reading their entries, as Debug › App logs… shows them.</summary>
public sealed class AppLogToolProvider(IAppLogHost host) : IMcpToolProvider
{
    public string Id => "logs";
    public string Title => "App logs";
    public string Summary => "Find the log files the app writes (Serilog, Microsoft.Extensions.Logging, NLog) and read their entries, filtered by level, category, text and time, or as the messages that repeat most.";

    public string Instructions =>
        """
        logs_list finds the log files of the startup project (or another project): in its build output, the logs folders under it, the paths Serilog's appsettings and NLog.config name, and the app's folders in %LOCALAPPDATA% and %APPDATA%. Files written since WpfStudio last started the app come first.
        logs_read reads one of those files, or any file under the solution folder, as entries: time, level, category, message and exception. To debug a failure, read with minLevel warning and thisRun true first, then narrow with text or category; groups true shows what repeats most.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new AppLogTools(host));
}

internal sealed class AppLogTools(IAppLogHost host)
{
    /// <summary>The most entries or groups one call returns, and how much of a file it reads at most (its end).</summary>
    public const int MostEntries = 500, MostGroups = 100, MostSets = 50, MostFilesPerSet = 10;
    public const long MostBytes = 64L * 1024 * 1024;
    /// <summary>Text kept per field; the whole answer stays near <see cref="Budget"/> characters by leaving out older entries.</summary>
    public const int MostException = 4096, MostMessage = 4096, MostProperties = 20, MostPropertyValue = 300, Budget = 200_000;
    private static readonly TimeSpan PatternLimit = TimeSpan.FromMilliseconds(200);

    [McpServerTool(Name = "logs_list", Title = "List the app's log files", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the log files of a project's app, as Debug › App logs… finds them: in its build output and the logs folders under it, where its appsettings*.json tells Serilog's File sink to write, where its NLog.config writes, and in %LOCALAPPDATA% and %APPDATA% folders named after it. Rolling files (app-20241218.log, app.log.1) are one set, newest file first. Each has its size and last write time; sets written since WpfStudio last started the app come first. Use logs_read to read one.")]
    public async Task<AppLogList> List(
        [Description("The project's name, file name or path; empty for the startup project.")] string? project = null,
        CancellationToken cancellationToken = default)
    {
        var sources = await Find(project, cancellationToken).ConfigureAwait(false);
        var sets = sources.Found.Sets;
        var rows = sets.Take(MostSets).Select(set => new AppLogSetRow(set.Name, set.Folder, set.Origin, set.Size, ToolInput.Time(set.Newest.LastWrite),
            [.. set.Files.Take(MostFilesPerSet).Select(file => new AppLogFileRow(file.Path, file.Size, ToolInput.Time(file.LastWrite)))],
            set.Files.Count > MostFilesPerSet ? set.Files.Count - MostFilesPerSet : null,
            sources.ThisRunStarted is { } started && set.Newest.LastWrite >= started ? true : null)).ToArray();
        string? note = sets.Count == 0
            ? $"No log files were found for {sources.Project}. Searched: {string.Join(", ", sources.Found.Searched.Take(20))}{(sources.Found.Searched.Count == 0 ? "nothing: the project has no build output yet" : "")}. Build and run it, or pass logs_read a file under the solution folder."
            : sets.Count > rows.Length ? $"{sets.Count - rows.Length} more sets are not shown." : null;
        if (sources.Found.Truncated) note = (note is null ? "" : note + " ") + "The search stopped at its limits of depth, folders or files; some files may be missing.";
        return new(sources.Project, rows, sources.ThisRunStarted is { } run ? ToolInput.Time(run) : null, note);
    }

    [McpServerTool(Name = "logs_read", Title = "Read a log file's entries", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads a log file as entries: time, level, category, message and exception, with properties for JSON logs. Serilog (text, compact and JSON), Microsoft.Extensions.Logging (simple and JSON console), NLog and log4net pipe layouts and any timestamped text are recognised from the file's first lines. Returns the newest matching entries (or, with groups, the messages that repeat most), counts by level, and truncated when something was left out. Only files logs_list finds, or files under the solution folder, can be read; a file larger than 64 MB is read from its last 64 MB.")]
    public async Task<AppLogReadResult> Read(
        [Description("A file logs_list printed, or a file under the solution folder (full or relative to it). Empty for the newest file of the first set logs_list finds.")] string? path = null,
        [Description("The project whose logs the file belongs to, for logs_list's files outside the solution; empty for the startup project.")] string? project = null,
        [Description("The lowest level to keep: trace, debug, information, warning, error or fatal. Empty keeps every level.")] string? minLevel = null,
        [Description("Keep entries whose message, exception, category or a property contains this text, ignoring case; a .NET regular expression with regex true. At most 500 characters.")] string? text = null,
        [Description("Read text as a .NET regular expression, with a time limit of 200 ms per entry.")] bool regex = false,
        [Description("Keep entries of this category, or below it up to a dot: \"MyApp.Orders\" keeps MyApp.Orders.Checkout.")] string? category = null,
        [Description("Keep entries at or after this time: an ISO 8601 time (2024-05-01T12:00:00+02:00; without an offset it is the user's local time), or a span back from now such as 30s, 15m, 2h or 1d.")] string? since = null,
        [Description("Keep entries at or before this time, written like since.")] string? until = null,
        [Description("Keep entries written since WpfStudio last started the app. Refused when it has not started it in this session.")] bool thisRun = false,
        [Description("How many of the newest matching entries to return, 1 to 500; with groups, how many groups, 1 to 100.")] int last = 100,
        [Description("Return the messages that repeat most among the matching entries, grouped by template or by the message with numbers and values masked, instead of entries.")] bool groups = false,
        CancellationToken cancellationToken = default)
    {
        var sources = await Find(project, cancellationToken).ConfigureAwait(false);
        string file = Allowed(path, sources);
        var query = Query(minLevel, text, regex, category, since, until, thisRun, sources);
        int count = groups ? Math.Clamp(last, 1, MostGroups) : Math.Clamp(last, 1, MostEntries);
        return await Task.Run(() => ReadFile(file, query, count, groups, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private async Task<AppLogSources> Find(string? project, CancellationToken cancellationToken)
    {
        if (project is { Length: > 300 }) throw new McpException("project is longer than 300 characters. Pass the project's name, file name or path.");
        try
        {
            return await host.FindLogsAsync(string.IsNullOrWhiteSpace(project) ? null : project.Trim(), cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ToolInput.Clip(ex.Message, 2000)!);
        }
    }

    /// <summary>The file to read: one the search found, or one under the solution folder. Anything else on the machine is refused.</summary>
    internal static string Allowed(string? path, AppLogSources sources)
    {
        var listed = sources.Found.Sets.SelectMany(set => set.Files).Select(file => file.Path).ToArray();
        string wanted = (path ?? "").Trim();
        if (wanted.Length > 1000) throw new McpException("path is longer than 1,000 characters. Pass a path logs_list printed.");
        if (wanted.Length == 0)
        {
            if (listed.Length > 0) return listed[0];
            throw new McpException($"No log files were found for {sources.Project}, so give a path: a file under the solution folder{(sources.SolutionFolder is { } folder ? $" ({folder})" : "")}.");
        }
        string full;
        try
        {
            full = Path.GetFullPath(Path.IsPathFullyQualified(wanted) || sources.SolutionFolder is not { } root ? wanted : Path.Combine(root, wanted));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new McpException($"'{wanted}' is not a valid file path.");
        }
        bool found = listed.Any(file => ToolInput.SamePath(file, full));
        if (!found)
        {
            string why = $"{full} is not a log file logs_list finds for {sources.Project}" + (sources.SolutionFolder is { } solution ? $", nor under the solution folder ({solution})" : ", and no solution is open")
                + ". logs_read reads the app's logs only, not other files on the machine: pass a path logs_list printed, or a file in the solution.";
            if (sources.SolutionFolder is not { } solutionFolder || !ToolInput.IsAtOrUnder(full, Path.GetFullPath(solutionFolder))) throw new McpException(why);
            // A link inside the solution can lead out of it: what counts is where the path ends up.
            try
            {
                string target = ToolInput.WithLinksResolved(full);
                if (!ToolInput.IsAtOrUnder(target, ToolInput.WithLinksResolved(Path.GetFullPath(solutionFolder)))) throw new McpException($"{full} is a link that leads to {target}, outside the solution folder. " + why);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new McpException($"{full} could not be followed to the file it stands for: {ex.Message}");
            }
        }
        if (!File.Exists(full)) throw new McpException(Directory.Exists(full) ? $"{full} is a folder. Give a file; logs_list lists them." : $"There is no file at {full}. logs_list lists the files that exist.");
        return full;
    }

    internal static AppLogQuery Query(string? minLevel, string? text, bool regex, string? category, string? since, string? until, bool thisRun, AppLogSources sources)
    {
        IReadOnlySet<AppLogLevel>? levels = null;
        if (!string.IsNullOrWhiteSpace(minLevel))
            levels = AppLogLevels.Parse(minLevel) is { } level ? AppLogQuery.From(level) : throw new McpException($"'{ToolInput.Clip(minLevel, 40)}' is not a level. Use trace, debug, information, warning, error or fatal.");
        text = string.IsNullOrEmpty(text) ? null : text;
        if (text is { Length: > 500 }) throw new McpException("text is longer than 500 characters. Search for a shorter, telling part of the message.");
        if (regex && text is not null && AppLogSearch.PatternProblem(text) is { } problem) throw new McpException(problem + " Fix the pattern, or search with regex false.");
        category = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
        if (category is { Length: > 300 }) throw new McpException("category is longer than 300 characters.");
        var from = Time(since, nameof(since));
        var to = Time(until, nameof(until));
        if (thisRun)
        {
            if (sources.ThisRunStarted is not { } started) throw new McpException($"WpfStudio has not started {sources.Project} in this session, so there is no run to read from. Use since instead, such as 15m.");
            if (from is null || started > from) from = started;
        }
        if (from is { } a && to is { } b && a > b) throw new McpException($"since ({ToolInput.Time(a)}) is after until ({ToolInput.Time(b)}).");
        return new() { Levels = levels, Text = text, IsRegex = regex, Category = category, Since = from, Until = to, RegexTimeout = PatternLimit };
    }

    /// <summary>An ISO 8601 time, or a span back from now: 30s, 15m, 2h, 1d.</summary>
    private static DateTimeOffset? Time(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.Length is >= 2 and <= 8 && char.IsAsciiLetter(value[^1]) && double.TryParse(value.AsSpan(0, value.Length - 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double amount) && amount >= 0)
        {
            TimeSpan? span = char.ToLowerInvariant(value[^1]) switch
            {
                's' => TimeSpan.FromSeconds(amount),
                'm' => TimeSpan.FromMinutes(amount),
                'h' => TimeSpan.FromHours(amount),
                'd' => TimeSpan.FromDays(Math.Min(amount, 3650)),
                _ => null,
            };
            if (span is { } back) return DateTimeOffset.Now - back;
        }
        if (AppLogJson.TimeOf(value) is { Time: { } time }) return time;
        throw new McpException($"{name} '{ToolInput.Clip(value, 60)}' is neither an ISO 8601 time (2024-05-01T12:00:00+02:00) nor a span back from now (30s, 15m, 2h, 1d).");
    }

    internal static AppLogReadResult ReadFile(string file, AppLogQuery query, int count, bool groups, CancellationToken cancellationToken, long mostBytes = MostBytes)
    {
        var index = new AppLogIndex(file, mostBytes);
        try
        {
            index.Update(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"{file} could not be read: {ex.Message}");
        }
        var matches = AppLogSearch.Run(index, query, cancellationToken: cancellationToken);
        var levels = new Dictionary<string, int>();
        foreach (int position in matches.Positions)
        {
            string level = Level(index[position].Level);
            levels[level] = levels.GetValueOrDefault(level) + 1;
        }
        var notes = new List<string>();
        bool truncated = false;
        if (index.StartOffset > 0)
        {
            truncated = true;
            notes.Add($"The file is {Size(index.Length)}; only its last {Size(mostBytes)} were read{(index.Count > 0 ? $", from line {index[0].Line:N0} on" : "")}.");
        }
        if (matches.TimedOut > 0) notes.Add($"The pattern took too long on {matches.TimedOut} entries, which count as not matching.");
        string format = AppLogFormatDetector.Describe(index.Format);
        if (groups)
        {
            var found = AppLogSearch.Group(index.Read(matches.Positions, cancellationToken), count, cancellationToken);
            int distinct = found.Count;
            var rows = found.Select(group => new AppLogGroupRow(ToolInput.Clip(group.Key, 500)!, Level(group.Level), group.Count,
                group.First is { } first ? Stamp(first) : null, group.Last is { } lastTime ? Stamp(lastTime) : null)).ToArray();
            if (rows.Length == count && matches.Positions.Count > rows.Sum(row => row.Count))
            {
                truncated = true;
                notes.Add($"Only the {count} groups that repeat most are shown.");
            }
            return new(file, format, index.Count, matches.Positions.Count, levels, truncated, Groups: rows, Note: Join(notes, distinct == 0 ? "No entry matches." : null));
        }
        var newest = matches.Positions.Skip(Math.Max(0, matches.Positions.Count - count)).ToArray();
        var entries = new List<AppLogEntryRow>(newest.Length);
        int used = 0, left = 0;
        bool clipped = false;
        // Newest first, so a long answer keeps the entries nearest the end of the file.
        foreach (var entry in index.Read(Enumerable.Reverse(newest), cancellationToken))
        {
            var row = Row(entry, ref clipped);
            int size = row.Message.Length + (row.Exception?.Length ?? 0) + (row.Properties?.Sum(p => p.Key.Length + p.Value.Length) ?? 0) + 80;
            if (used + size > Budget && entries.Count > 0)
            {
                left = newest.Length - entries.Count;
                break;
            }
            used += size;
            entries.Add(row);
        }
        entries.Reverse();
        if (matches.Positions.Count > entries.Count) truncated = true;
        if (left > 0) notes.Add($"{left} more of the requested entries were left out to keep the answer short; narrow the filters or ask for fewer.");
        else if (matches.Positions.Count > entries.Count) notes.Add($"These are the newest {entries.Count} of {matches.Positions.Count:N0} matching entries.");
        if (clipped)
        {
            truncated = true;
            notes.Add($"Long messages and exceptions were cut at {MostException:N0} characters, and properties at {MostProperties} per entry.");
        }
        return new(file, format, index.Count, matches.Positions.Count, levels, truncated, Items: entries, Note: Join(notes, matches.Positions.Count == 0 ? "No entry matches." : null));
    }

    private static AppLogEntryRow Row(AppLogEntry entry, ref bool clipped)
    {
        string message = Cut(entry.Message, MostMessage, ref clipped)!;
        string? exception = Cut(entry.Exception, MostException, ref clipped);
        Dictionary<string, string>? properties = null;
        if (entry.Properties.Count > 0)
        {
            properties = [];
            foreach (var property in entry.Properties)
            {
                if (properties.Count >= MostProperties)
                {
                    clipped = true;
                    break;
                }
                properties.TryAdd(property.Name, Cut(property.Value, MostPropertyValue, ref clipped)!);
            }
        }
        return new(entry.Line, Level(entry.Level), message, entry.Time is { } time ? Stamp(time, entry.TimeHasOffset) : null, entry.Category, exception, properties);
    }

    private static string? Cut(string? text, int most, ref bool clipped)
    {
        if (text is null || text.Length <= most) return text;
        clipped = true;
        return ToolInput.Clip(text, most);
    }

    private static string Stamp(DateTimeOffset time, bool withOffset = true) =>
        time.ToString(withOffset ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string Level(AppLogLevel level) => level.ToString().ToLowerInvariant();

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";

    private static string? Join(List<string> notes, string? first)
    {
        if (first is not null) notes.Insert(0, first);
        return notes.Count == 0 ? null : string.Join(" ", notes);
    }
}

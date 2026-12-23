using System.Diagnostics;
using ModelContextProtocol;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

/// <summary>A step of work that takes a while, as the IDE describes it. <paramref name="Done"/> of <paramref name="Total"/> when it can be counted.</summary>
public sealed record StudioProgress(string Message, int? Done = null, int? Total = null);

/// <summary>
/// What the tools for building, testing, code and debugging share: how a model's path, project name and page become
/// the IDE's, and how a long text or a long wait is kept within bounds.
/// </summary>
internal static class ToolInput
{
    public const string NoWorkspace = "No solution or folder is open in WpfStudio. Ask the user to open one, then try again.";
    public const string AllowBuildHint = "The user can allow building and testing in WpfStudio under Settings > Agents > Build and test.";
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(1);

    public static bool IsXaml(string? path) => path is not null && path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);

    /// <summary>The .xaml file of the solution that <paramref name="path"/> names.</summary>
    /// <exception cref="McpException">It is not one, or there is none.</exception>
    public static async Task<string> XamlFileAsync(IStudioHost studio, string path, CancellationToken cancellationToken)
    {
        string full = await FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (!IsXaml(full)) throw new McpException($"{Path.GetFileName(full)} is not a XAML file. Pass the .xaml file of the view to render.");
        return File.Exists(full) ? full : throw new McpException($"There is no file at {full}.");
    }

    /// <summary>The folder relative paths are read against: the open folder, or the folder of the open solution or project.</summary>
    public static string? Folder(StudioWorkspace workspace) =>
        workspace.Path is not { Length: > 0 } path ? null : Directory.Exists(path) ? path : Path.GetDirectoryName(path);

    /// <summary>
    /// A full path from a full path, or from one relative to the workspace folder. The file need not exist, but it must lie
    /// in the folder of the open solution: these tools read and change the user's code, and nothing else on the machine.
    /// </summary>
    public static async Task<string> FilePathAsync(IStudioHost studio, string path, CancellationToken cancellationToken)
    {
        path = (path ?? "").Trim();
        if (path.Length == 0) throw new McpException("Give a file path: a full path, or one relative to the folder of the open solution.");
        var workspace = await studio.GetWorkspaceAsync(cancellationToken).ConfigureAwait(false);
        string folder = Folder(workspace) ?? throw new McpException(NoWorkspace);
        string full;
        try { full = Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(folder, path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { throw new McpException($"'{path}' is not a valid file path."); }
        if (!IsAtOrUnder(full, Path.GetFullPath(folder)))
            throw new McpException($"{full} is outside the folder of the open solution ({folder}). These tools work on the solution's own files only.");
        // A link or junction inside the folder can lead out of it: what counts is where the path ends up.
        string target, resolvedFolder;
        try { target = WithLinksResolved(full); resolvedFolder = WithLinksResolved(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new McpException($"{full} could not be followed to the file it stands for: {ex.Message}"); }
        if (!IsAtOrUnder(target, resolvedFolder))
            throw new McpException($"{full} is a link that leads to {target}, outside the folder of the open solution ({folder}). These tools work on the solution's own files only.");
        return full;
    }

    /// <summary>The path with every symbolic link or junction on the way replaced by its final target.</summary>
    /// <exception cref="IOException">A link could not be followed, such as one that leads in a circle.</exception>
    internal static string WithLinksResolved(string full)
    {
        string root = Path.GetPathRoot(full) ?? "";
        string current = root;
        foreach (string part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } linked) next = Path.GetFullPath(linked.FullName);
            current = next;
        }
        return current;
    }

    /// <summary>A project of the open workspace by its name, its file name or its path.</summary>
    public static async Task<StudioProject> ProjectAsync(IStudioHost studio, string project, CancellationToken cancellationToken)
    {
        var workspace = await studio.GetWorkspaceAsync(cancellationToken).ConfigureAwait(false);
        if (workspace.Projects.Count == 0)
            throw new McpException(workspace.Path is null ? NoWorkspace : "The open workspace has no projects loaded. It may still be loading (try again in a moment), or it is a folder without a project.");
        string wanted = (project ?? "").Trim();
        var named = workspace.Projects.Where(p => p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p.ProjectPath).Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (named.Length == 1) return named[0];
        if (named.Length > 1) throw new McpException($"{named.Length} projects are named '{wanted}'. Pass the path of the one you mean: {string.Join(", ", named.Select(p => p.ProjectPath))}.");
        if (wanted.Length > 0)
        {
            string full = Path.IsPathFullyQualified(wanted) || Folder(workspace) is not { } folder ? wanted : Path.GetFullPath(Path.Combine(folder, wanted));
            if (workspace.Projects.FirstOrDefault(p => SamePath(p.ProjectPath, full)) is { } byPath) return byPath;
        }
        throw new McpException($"No project of the open solution is named '{wanted}' or has that path. Its projects are: {string.Join(", ", workspace.Projects.Select(p => p.Name))}. studio_get_workspace lists them with their paths.");
    }

    public static bool SamePath(string? left, string? right) => left is not null && right is not null && string.Equals(Normalized(left), Normalized(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/> is <paramref name="fileOrFolder"/> or lies below it.</summary>
    public static bool IsAtOrUnder(string? path, string fileOrFolder)
    {
        if (path is null) return false;
        string full = Normalized(path), root = Normalized(fileOrFolder);
        return full.Equals(root, StringComparison.OrdinalIgnoreCase)
            || (full.Length > root.Length && full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full[root.Length] is '/' or '\\');
    }

    private static string Normalized(string path) => path.TrimEnd('/', '\\');

    /// <summary>One page of a list, and where the next one starts when there is one.</summary>
    public static (IReadOnlyList<T> Items, int? NextOffset) Page<T>(IReadOnlyList<T> all, int offset, int limit, int most)
    {
        if (offset < 0) throw new McpException("offset starts at 0.");
        limit = Math.Clamp(limit, 1, most);
        var items = all.Skip(offset).Take(limit).ToArray();
        return (items, offset + items.Length < all.Count ? offset + items.Length : null);
    }

    /// <summary>A text short enough to read, saying how much was left out.</summary>
    public static string? Clip(string? text, int most)
    {
        if (text is null || text.Length <= most) return text;
        return string.Concat(text.AsSpan(0, most), $"… ({text.Length - most:N0} more characters)");
    }

    /// <summary>The first lines of a text, saying how many were left out.</summary>
    public static string? FirstLines(string? text, int most)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var lines = text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        return lines.Length <= most ? string.Join('\n', lines) : string.Join('\n', lines.Take(most)) + $"\n… ({lines.Length - most:N0} more lines)";
    }

    public static ProblemSeverity Severity(string? severity) =>
        "Error".Equals(severity, StringComparison.OrdinalIgnoreCase) ? ProblemSeverity.Error
        : "Warning".Equals(severity, StringComparison.OrdinalIgnoreCase) ? ProblemSeverity.Warning : ProblemSeverity.Info;

    /// <summary>A diagnostic as a row. Build output names files without a position as line 0, which a reader would take for a place.</summary>
    public static ProblemRow Row(WorkspaceDiagnostic diagnostic, ProblemOrigin? origin = null) => new(
        Severity(diagnostic.Severity), Clip(diagnostic.Message, 1000) ?? "", string.IsNullOrEmpty(diagnostic.Id) ? null : diagnostic.Id,
        string.IsNullOrEmpty(diagnostic.Path) ? null : diagnostic.Path, diagnostic.Line > 0 ? diagnostic.Line : null, diagnostic.Line > 0 && diagnostic.Column > 0 ? diagnostic.Column : null,
        diagnostic.ProjectName ?? (diagnostic.ProjectPath is { Length: > 0 } project ? Path.GetFileNameWithoutExtension(project) : null), origin);

    /// <summary>Errors first, then by place, so that a bounded list keeps what matters most.</summary>
    public static IEnumerable<T> MostSevereFirst<T>(IEnumerable<T> rows, Func<T, WorkspaceDiagnostic> diagnostic) => rows
        .OrderBy(row => (int)Severity(diagnostic(row).Severity))
        .ThenBy(row => diagnostic(row).Path ?? "", StringComparer.OrdinalIgnoreCase)
        .ThenBy(row => diagnostic(row).Line).ThenBy(row => diagnostic(row).Column);

    public static string Time(DateTimeOffset time) => time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Runs work the IDE narrates, and passes its narration on to the client: the first message at once, later ones at
    /// most once a second, and the elapsed time when the IDE says nothing. A client that hears nothing gives up on a
    /// long call.
    /// </summary>
    public static async Task<T> WithProgressAsync<T>(Func<IProgress<StudioProgress>, Task<T>> start, IProgress<ProgressNotificationValue>? progress, string what, CancellationToken cancellationToken)
    {
        var relay = new ProgressRelay(progress, what);
        var work = start(relay);
        if (progress is null) return await work.ConfigureAwait(false);
        while (await Task.WhenAny(work, Task.Delay(ProgressInterval, cancellationToken)).ConfigureAwait(false) != work)
        {
            // The work watches the same token and ends by itself; only the reporting stops here.
            if (cancellationToken.IsCancellationRequested) break;
            relay.Tick();
        }
        return await work.ConfigureAwait(false);
    }

    private sealed class ProgressRelay(IProgress<ProgressNotificationValue>? client, string what) : IProgress<StudioProgress>
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly object _gate = new();
        private StudioProgress? _latest;
        private TimeSpan? _sent;

        public void Report(StudioProgress value)
        {
            if (client is null) return;
            lock (_gate)
            {
                _latest = value;
                if (_sent is { } sent && _clock.Elapsed - sent < ProgressInterval) return;
                Send();
            }
        }

        public void Tick() { lock (_gate) Send(); }

        private void Send()
        {
            _sent = _clock.Elapsed;
            float seconds = (float)Math.Round(_clock.Elapsed.TotalSeconds);
            // Progress must only grow, so it counts seconds; the IDE's own count goes into the message.
            client!.Report(_latest is { } latest
                ? new() { Progress = seconds, Message = $"{what}: {Clip(latest.Message, 200)}" + (latest.Done is { } done ? latest.Total is { } total ? $" ({done:N0} of {total:N0})" : $" ({done:N0})" : "") }
                : new() { Progress = seconds, Message = $"{what}: {seconds:N0} s" });
        }
    }
}

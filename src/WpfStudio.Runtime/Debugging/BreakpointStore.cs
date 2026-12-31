using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Contracts.Debugging;
using WpfStudio.Core.Debugging.DebugInline;
using WpfStudio.Core.IO;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Text;

namespace WpfStudio.Runtime.Debugging;

/// <summary>A workspace's breakpoints and watch expressions, and the file that keeps them between sessions.</summary>
/// <param name="directory">Where the workspace files go; the user's profile unless a test says otherwise.</param>
public sealed class BreakpointStore(string? directory = null)
{
    private readonly string directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfStudio", "debugging");
    private readonly SemaphoreSlim turn = new(1, 1);
    private string? statePath;
    /// <summary>Writes the temporary file. A test holds it to make saves overlap.</summary>
    internal Func<string, string, Task> WriteFile { get; init; } = (path, text) => File.WriteAllTextAsync(path, text);
    public ObservableCollection<BreakpointViewModel> Breakpoints { get; } = [];
    public List<string> WatchExpressions { get; } = [];

    /// <summary>Expressions kept on a line, whose values the editor shows there while the program is stopped.</summary>
    public List<PinnedExpression> Pinned { get; } = [];

    /// <summary>Breakpoints on every method of a name, kept with the source breakpoints.</summary>
    public ObservableCollection<FunctionBreakpointViewModel> FunctionBreakpoints { get; } = [];
    /// <summary>Which exceptions stop the program in this workspace.</summary>
    public ExceptionBreakSettings ExceptionSettings { get; set; } = ExceptionBreakSettings.Default;
    public IEnumerable<string> Files => Breakpoints.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase);
    public SourceBreakpoint[] ToModels() => Breakpoints.Select(x => x.ToModel()).ToArray();
    /// <summary>The breakpoints on the lines the program was built with.</summary>
    internal SourceBreakpoint[] ToRequests() => Breakpoints.Select(x => x.ToRequest()).ToArray();
    public BreakpointViewModel[] EnabledIn(string path) => Breakpoints.Where(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase) && x.Enabled).ToArray();

    /// <param name="programLine">Where the running program has the line, when an edit has moved it.</param>
    public void Toggle(string path, int line, int? programLine = null)
    {
        var existing = Breakpoints.FirstOrDefault(x => x.Line == line && string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Breakpoints.Remove(existing);
            return;
        }
        var added = new BreakpointViewModel
        {
            Path = path,
            Line = line
        };
        added.PlaceInProgram(programLine ?? line);
        Breakpoints.Add(added);
    }

    /// <summary>The breakpoint a stop belongs to: the adapter's ids when it reports them, or else the source line it bound to.</summary>
    public BreakpointViewModel? FindHit(IReadOnlySet<int> ids, string path, int line) =>
        Breakpoints.FirstOrDefault(b => b.Enabled && b.AdapterId is { } id && ids.Contains(id))
        ?? Breakpoints.FirstOrDefault(b => b.Enabled && (b.BoundProgramLine ?? b.ProgramLine) == line && string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<BreakpointViewModel> Matching(DapBreakpoint changed) =>
        Breakpoints.Where(x => changed.Id is not null && x.AdapterId == changed.Id || x.ProgramLine == changed.Line && string.Equals(x.Path, changed.SourcePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The text of a file changed from <paramref name="before"/> to <paramref name="after"/>: its breakpoints stay with their
    /// lines, and of two that meet on one line the first is kept. While a program is <paramref name="running"/> it keeps the
    /// lines it was built with. Pinned expressions move the same way.
    /// </summary>
    public BreakpointMoves Follow(string path, string before, string after, bool running)
    {
        var inFile = Breakpoints.Where(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var pins = Enumerable.Range(0, Pinned.Count).Where(at => string.Equals(Pinned[at].Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (inFile.Length + pins.Length == 0) return BreakpointMoves.None;
        var lines = LineAnchors.Follow(before, after, [.. inFile.Select(item => item.Line), .. pins.Select(at => Pinned[at].Line)]);
        int lineCount = after.AsSpan().Count('\n') + 1;
        var taken = new HashSet<int>();
        var moves = BreakpointMoves.None;
        for (int index = 0; index < pins.Length; index++)
        {
            var pin = Pinned[pins[index]];
            int line = Math.Clamp(lines[inFile.Length + index], 1, lineCount);
            if (line == pin.Line) continue;
            Pinned[pins[index]] = pin with { Line = line };
            moves |= BreakpointMoves.Moved;
        }
        for (int index = 0; index < inFile.Length; index++)
        {
            int line = Math.Clamp(lines[index], 1, lineCount);
            if (!taken.Add(line))
            {
                Breakpoints.Remove(inFile[index]);
                moves |= BreakpointMoves.Joined;
            }
            else if (line != inFile[index].Line)
            {
                inFile[index].MoveTo(line, running);
                moves |= BreakpointMoves.Moved;
            }
        }
        return moves;
    }

    /// <summary>Files were renamed or moved: their breakpoints and pinned expressions go with them. True when there were any.</summary>
    public bool FollowMoves(IReadOnlyList<FileMove> moves)
    {
        bool any = false;
        foreach (var breakpoint in Breakpoints)
        {
            if (FileMoves.Follow(breakpoint.Path, moves) is not { } target) continue;
            breakpoint.Path = target;
            any = true;
        }
        for (int index = 0; index < Pinned.Count; index++)
        {
            if (FileMoves.Follow(Pinned[index].Path, moves) is not { } target) continue;
            Pinned[index] = Pinned[index] with { Path = target };
            any = true;
        }
        return any;
    }

    /// <summary>A session begins. What edits moved since its program was built stays known.</summary>
    public void ResetForSession()
    {
        foreach (var breakpoint in Breakpoints)
        {
            breakpoint.HitCount = 0;
            breakpoint.AdapterId = null;
            breakpoint.BoundLine = null;
        }
    }

    /// <summary>The program that was built is not looked at any more: the next one is built from the text as it is now.</summary>
    public void ForgetProgram()
    {
        foreach (var breakpoint in Breakpoints) breakpoint.ForgetProgram();
    }

    public void MarkPending()
    {
        foreach (var breakpoint in Breakpoints)
        {
            breakpoint.Status = "Pending";
            breakpoint.ForgetProgram();
        }
        foreach (var function in FunctionBreakpoints) function.Status = "Pending";
    }

    /// <summary>Replaces the contents with the workspace's saved state. Throws <see cref="IOException"/> or <see cref="JsonException"/> when that cannot be read, leaving them empty.</summary>
    public async Task LoadAsync(string workspacePath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20];
        await turn.WaitAsync(); // A save still in progress belongs to the workspace being left.
        try
        {
            statePath = Path.Combine(directory, hash + ".json");
            Breakpoints.Clear(); WatchExpressions.Clear(); Pinned.Clear(); FunctionBreakpoints.Clear(); ExceptionSettings = ExceptionBreakSettings.Default;
            if (!File.Exists(statePath)) return;
            var state = JsonSerializer.Deserialize<DebugWorkspaceState>(await SharedFile.ReadAllTextAsync(statePath));
            if (state is null) return;
            foreach (var item in state.Breakpoints) Breakpoints.Add(new BreakpointViewModel { Path = item.Path, Line = item.Line, Condition = item.Condition ?? "", Enabled = item.Enabled, HitCondition = item.HitCondition ?? "", LogMessage = item.LogMessage ?? "" });
            WatchExpressions.AddRange(state.Watches);
            Pinned.AddRange(state.Pinned ?? []);
            // A file from before these settings has none, and keeps the behaviour it had: stop where your code leaves an exception unhandled.
            ExceptionSettings = state.Exceptions?.Normalized() ?? ExceptionBreakSettings.Default;
            foreach (var item in state.Functions ?? []) if (item.Name.Trim().Length > 0) FunctionBreakpoints.Add(new() { Name = item.Name.Trim(), Condition = item.Condition ?? "", Enabled = item.Enabled });
        }
        finally { turn.Release(); }
    }

    public async Task SaveAsync()
    {
        // Rapid breakpoint toggles overlap, and their writes can finish out of order. One at a time, each reading the state when its turn
        // comes, the last save always holds the newest state. The turn resumes on the caller's context, because that state belongs to the UI thread.
        await turn.WaitAsync();
        try
        {
            if (statePath is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
            // Unique because another WpfStudio can have this workspace open.
            var temporary = statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await WriteFile(temporary, JsonSerializer.Serialize(new DebugWorkspaceState(ToModels(), WatchExpressions.ToArray(), ExceptionSettings, [.. FunctionBreakpoints.Select(item => item.ToModel())], [.. Pinned])));
                File.Move(temporary, statePath, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { turn.Release(); }
    }

    private sealed record DebugWorkspaceState(SourceBreakpoint[] Breakpoints, string[] Watches, ExceptionBreakSettings? Exceptions = null, FunctionBreakpoint[]? Functions = null, PinnedExpression[]? Pinned = null);
}

/// <summary>What an edit did to a file's breakpoints.</summary>
[Flags]
public enum BreakpointMoves
{
    None = 0,
    /// <summary>At least one is on another line now.</summary>
    Moved = 1,
    /// <summary>Two came to be on one line, and one of them is gone.</summary>
    Joined = 2
}

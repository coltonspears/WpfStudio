using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Workbench;

/// <summary>What the command palette needs beyond <see cref="IWorkbenchHost"/>: the command catalog, file entries and symbol search.</summary>
public interface ICommandPaletteHost : IWorkbenchHost
{
    /// <summary>Every shell command, grouped the same way as the menus.</summary>
    IEnumerable<PaletteEntry> CommandEntries();
    /// <summary>An entry that opens <paramref name="path"/>, with its location as the detail.</summary>
    PaletteEntry FileEntry(string path);
    /// <summary>The workspace folder, or empty when none is open.</summary>
    string WorkspaceRoot { get; }
    bool IsSymbolSearchAvailable { get; }
    Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(string query, CancellationToken token);
    /// <summary>Files that were in front, the latest first, without the one that is now.</summary>
    IReadOnlyList<string> RecentFiles { get; }
    /// <summary>Places edited or jumped from lately, the latest first, each with its code.</summary>
    IReadOnlyList<PaletteEntry> RecentLocationEntries() => [];
    /// <summary>What the active file declares, or null when there is no file whose structure is known.</summary>
    Task<DocumentOutline?> GetOutlineAsync(CancellationToken token);
    void PaletteOpenChanged();
    /// <summary>The line the active file's caret is on and how many lines the file has, for "go to line"; null when no file is in front.</summary>
    (int Line, int Count)? ActiveLines => null;
    /// <summary>Shows a place in the active file while the palette stays open, so a line is seen before it is accepted.</summary>
    void PreviewLine(LineTarget target) { }
    /// <summary>The preview is over: the caret returns to where it was, unless the place was accepted and <see cref="GoToLineAsync"/> follows.</summary>
    void EndLinePreview(bool accepted) { }
    Task GoToLineAsync(LineTarget target) => Task.CompletedTask;
}

/// <summary>The declarations of the file at <paramref name="Path"/> and where its caret is.</summary>
public sealed record DocumentOutline(string Path, int Caret, IReadOnlyList<OutlineEntry> Entries);

public enum PaletteMode { Files, Recent, Commands, Symbols, Outline, Line, Locations }

/// <summary>
/// The unified palette: files by name, <c>#</c> for types and members across the solution, <c>@</c> for those of the active
/// file, <c>&gt;</c> for commands, <c>:</c> for a line of the active file. A file name may end in a line, as in
/// <c>Order.cs:120</c>. It also opens on the files used last.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject, IDisposable
{
    // Files and places can number in the thousands. The commands are a fixed list that people also browse, so it has room for all of them.
    private const int MaximumResults = 80, MaximumCommands = 1000, MaximumOutline = 1000;
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    private readonly ICommandPaletteHost _host;
    private CancellationTokenSource? _symbolSearch;
    // Asked for once each time the palette opens: while it is open, the file behind it does not change.
    private DocumentOutline? _outline;
    private bool _outlineKnown;
    private bool _recentOnly, _opening;
    // Go to line moves the editor behind the palette as a number is typed; closing without accepting moves it back.
    private bool _previewingLine, _lineAccepted;
    // Recent locations is a list of its own: no prefix leads to it, and typing filters it.
    private bool _locationsOnly;

    public CommandPaletteViewModel(ICommandPaletteHost host) => _host = host;

    public ObservableCollection<PaletteEntry> Results { get; } = [];

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value)
    {
        if (!value) EndLinePreview();
        _host.PaletteOpenChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommandMode), nameof(ModeLabel), nameof(Placeholder))]
    public partial PaletteMode Mode { get; set; }

    public bool IsCommandMode => Mode == PaletteMode.Commands;

    public string ModeLabel => Mode switch
    {
        PaletteMode.Commands => "Commands", PaletteMode.Symbols => "Symbols", PaletteMode.Outline => "File structure", PaletteMode.Recent => "Recent files", PaletteMode.Line => "Go to line", PaletteMode.Locations => "Recent locations", _ => "Files"
    };

    [ObservableProperty]
    public partial PaletteEntry? Selected { get; set; }

    public string Placeholder => Mode switch
    {
        PaletteMode.Commands => "Type a command name",
        PaletteMode.Recent => "Go to a file used recently",
        PaletteMode.Line => "A line, line:column, or +n and -n lines from here",
        PaletteMode.Locations => "Go to a place edited or visited recently",
        _ => "Go to file by name — # for a type or member, @ for this file's members, : for a line, > to run a command"
    };

    partial void OnQueryChanged(string value)
    {
        if (!_opening) Refresh();
    }

    public void OpenFiles() => Open("");
    /// <summary>Opens on the command list; a query such as <c>"&gt; Snippet: "</c> narrows it at once.</summary>
    public void OpenCommands(string query = ">") => Open(query);
    public void OpenSymbols() => Open("#");
    public void OpenOutline() => Open("@");
    public void OpenRecent() => Open("", recentOnly: true);
    /// <summary>Opens on "go to line" for the active file.</summary>
    public void OpenLine() => Open(":");
    public void OpenLocations() => Open("", locationsOnly: true);

    private void Open(string query, bool recentOnly = false, bool locationsOnly = false)
    {
        _recentOnly = recentOnly;
        _locationsOnly = locationsOnly;
        (_outline, _outlineKnown) = (null, false);
        _lineAccepted = false;
        // The list is made once, when both the query and the mode are set.
        _opening = true;
        try
        {
            Query = query;
            IsOpen = true;
        }
        finally
        {
            _opening = false;
        }
        Refresh();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private Task ExecuteAsync() => _host.GuardAsync(async () =>
    {
        var entry = Selected;
        if (entry == null) return;
        _lineAccepted = Mode == PaletteMode.Line;
        IsOpen = false;
        await entry.Execute();
    });

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int delta)
    {
        if (Results.Count == 0) return;
        var index = Selected == null ? -1 : Results.IndexOf(Selected);
        Selected = Results[Math.Clamp(index + delta, 0, Results.Count - 1)];
    }

    public void Refresh()
    {
        Results.Clear();
        var query = Query.TrimStart();
        if (_locationsOnly)
        {
            EndLinePreview();
            Mode = PaletteMode.Locations;
            RefreshLocations(query.Trim());
            return;
        }
        Mode = query.Length == 0 ? _recentOnly ? PaletteMode.Recent : PaletteMode.Files : query[0] switch
        {
            '>' => PaletteMode.Commands, '#' => PaletteMode.Symbols, '@' => PaletteMode.Outline, ':' => PaletteMode.Line, _ => _recentOnly ? PaletteMode.Recent : PaletteMode.Files
        };
        if (Mode is PaletteMode.Commands or PaletteMode.Symbols or PaletteMode.Outline or PaletteMode.Line) query = query[1..].Trim();
        if (Mode != PaletteMode.Line) EndLinePreview();
        if (Mode == PaletteMode.Symbols)
        {
            RefreshSymbols(query);
            return;
        }
        _symbolSearch?.Cancel();
        if (Mode == PaletteMode.Outline)
        {
            RefreshOutline(query);
            return;
        }
        if (Mode == PaletteMode.Line)
        {
            RefreshLine(query);
            return;
        }
        // "Order.cs:120" is the file and a line of it.
        var place = Mode == PaletteMode.Commands ? null : LineTarget.SplitFile(query);
        if (place is { } named) query = named.File;
        PaletteEntry FileAt(string path) => place is { Line: > 0 } at ? AtLine(_host.FileEntry(path), path, at.Line, at.Column) : _host.FileEntry(path);
        IEnumerable<PaletteEntry> results;
        if (Mode == PaletteMode.Commands)
        {
            var commands = _host.CommandEntries().ToList();
            results = query.Length == 0 ? commands : commands
                .Select(entry => (entry, score: Best(FuzzyScore(entry.Label, query), FuzzyScore(entry.Category + " " + entry.Label, query) - 6)))
                .Where(x => x.score != null).OrderByDescending(x => x.score).Select(x => x.entry);
        }
        else if (Mode == PaletteMode.Recent)
        {
            var root = _host.WorkspaceRoot;
            results = _host.RecentFiles.Select(path => Names(path, root))
                .Select(file => (path: file.Path, score: query.Length == 0 ? 0 : Best(FuzzyScore(file.Name, query), FuzzyScore(file.Relative, query) - 20)))
                .Where(x => x.score != null).OrderByDescending(x => x.score).Select(x => FileAt(x.path));
        }
        else
        {
            var root = _host.WorkspaceRoot;
            results = query.Length == 0
                ? _host.OpenDocumentPaths.Reverse().Concat(_host.WorkspaceFiles).Distinct(StringComparer.OrdinalIgnoreCase).Select(FileAt)
                : _host.OpenDocumentPaths.Reverse().Select(path => Names(path, root)).Concat(WorkspaceFileNames(root))
                .DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .Select(file => (path: file.Path, score: Best(FuzzyScore(file.Name, query), FuzzyScore(file.Relative, query) - 20)))
                .Where(x => x.score != null).OrderByDescending(x => x.score).ThenBy(x => x.path.Length).Select(x => FileAt(x.path));
        }
        foreach (var entry in results.Take(IsCommandMode ? MaximumCommands : MaximumResults)) Results.Add(entry);
        Selected = Results.FirstOrDefault();
    }

    /// <summary>A file entry that opens its file at a line, and says so.</summary>
    private PaletteEntry AtLine(PaletteEntry entry, string path, int line, int column) => entry with
    {
        Detail = (entry.Detail.Length > 0 ? entry.Detail + " · " : "") + "line " + line + (column > 1 ? ", column " + column : ""),
        Execute = () => _host.NavigateAsync(path, line, column)
    };

    /// <summary>
    /// ':' mode: one entry saying where Enter goes, while the editor behind shows that place. Without a place yet, the
    /// entry says what can be typed and nothing is selected, so Enter does nothing.
    /// </summary>
    private void RefreshLine(string query)
    {
        Selected = null;
        if (_host.ActiveLines is not { } lines)
        {
            Results.Add(Hint("Open a file to go to a line in it", ""));
            return;
        }
        var range = lines.Count == 1 ? "This file has one line" : $"Lines 1 – {lines.Count}";
        if (LineTarget.Parse(query, lines.Line, lines.Count) is not { } target)
        {
            EndLinePreview();
            Results.Add(Hint(query.Length == 0 ? "Type a line number" : "That is not a line number", $"{range} · the caret is on line {lines.Line} · 120:8 for a column · +5 or -5 from here"));
            return;
        }
        var entry = new PaletteEntry("Go to line " + target.Line + (target.Column > 1 ? ", column " + target.Column : ""),
            target.Clamped ? (target.Line == 1 ? "The first line" : $"The last line: this file has {lines.Count}") : $"{range} · the caret is on line {lines.Line}",
            () => _host.GoToLineAsync(target), Icon: "ArrowRight");
        Results.Add(entry);
        Selected = entry;
        _previewingLine = true;
        _host.PreviewLine(target);
    }

    private static PaletteEntry Hint(string label, string detail) => new(label, detail, () => Task.CompletedTask, Icon: "ArrowRight");

    private void EndLinePreview()
    {
        if (!_previewingLine) return;
        _previewingLine = false;
        _host.EndLinePreview(_lineAccepted);
    }

    // Each workspace file's name and workspace-relative path, the two texts a query is scored against. Worked out once for a list
    // of files, not for every file on every keystroke: the relative path alone costs two path normalizations per file.
    private (IReadOnlyList<string>? Files, string Root, (string Path, string Name, string Relative)[] Names) _workspaceFileNames = (null, "", []);

    private (string Path, string Name, string Relative)[] WorkspaceFileNames(string root)
    {
        var files = _host.WorkspaceFiles;
        if (!ReferenceEquals(files, _workspaceFileNames.Files) || root != _workspaceFileNames.Root)
            _workspaceFileNames = (files, root, files.Select(path => Names(path, root)).ToArray());
        return _workspaceFileNames.Names;
    }

    private static (string Path, string Name, string Relative) Names(string path, string root) =>
        (path, Path.GetFileName(path), Path.GetRelativePath(root.Length > 0 ? root : Path.GetPathRoot(path) ?? "", path));

    /// <summary>'#' mode: search types and members across the solution as the query changes.</summary>
    private void RefreshSymbols(string query)
    {
        _symbolSearch?.Cancel();
        _symbolSearch?.Dispose();
        _symbolSearch = new();
        Results.Clear();
        Selected = null;
        if (query.Length == 0) return;
        SearchSymbolsAsync(query, _symbolSearch.Token).Forget();
    }

    private async Task SearchSymbolsAsync(string query, CancellationToken token)
    {
        try
        {
            await Task.Delay(150, token); // Coalesce keystrokes into one worker query.
            if (!_host.IsSymbolSearchAvailable)
            {
                _host.ReportStatus("Symbol search needs the language worker. Open a solution or restart the language service.");
                return;
            }
            var results = await _host.SearchSymbolsAsync(query, token);
            if (token.IsCancellationRequested || !IsOpen) return;
            Results.Clear();
            foreach (var result in results) Results.Add(SymbolEntry(result));
            Selected = Results.FirstOrDefault();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) _host.ReportStatus("Symbol search: " + ex.Message);
        }
    }

    private PaletteEntry SymbolEntry(SymbolSearchResult result)
    {
        var location = result.Location;
        var where = $"{Path.GetFileName(location.Path)}:{location.Line}";
        return new(result.Name, result.Container is { Length: > 0 } container ? container + " · " + where : where,
            () => _host.NavigateAsync(location.Path, location.Line, location.Column), result.Kind, Icon: "Braces");
    }

    /// <summary>Recent locations: the latest first, or those a query matches by file name or code, best first.</summary>
    private void RefreshLocations(string query)
    {
        var places = _host.RecentLocationEntries();
        var results = query.Length == 0 ? places : places
            .Select(entry => (entry, score: Best(FuzzyScore(entry.Label, query), entry.Preview.Contains(query, IgnoreCase) ? 40 : null)))
            .Where(x => x.score != null).OrderByDescending(x => x.score).Select(x => x.entry);
        foreach (var entry in results.Take(MaximumResults)) Results.Add(entry);
        Selected = Results.FirstOrDefault();
    }

    /// <summary>'@' mode: the active file's declarations in order, or the ones a query matches, best first.</summary>
    private void RefreshOutline(string query)
    {
        Selected = null;
        if (!_outlineKnown)
        {
            _symbolSearch?.Dispose();
            _symbolSearch = new();
            LoadOutlineAsync(_symbolSearch.Token).Forget();
            return;
        }
        if (_outline is not { } outline) return;
        var entries = query.Length == 0 ? outline.Entries : outline.Entries
            .Select(entry => (entry, score: Best(FuzzyScore(entry.Name, query), FuzzyScore(entry.Container + "." + entry.Name, query) - 6)))
            .Where(x => x.score != null).OrderByDescending(x => x.score).Select(x => x.entry);
        OutlineEntry? around = null;
        foreach (var entry in entries.Take(MaximumOutline))
        {
            var item = new PaletteEntry(entry.Name, string.Join(" · ", new[] { entry.Type, entry.Container }.Where(part => part is { Length: > 0 })),
                () => _host.NavigateAsync(outline.Path, entry.Line, entry.Column), entry.Kind, Icon: "Braces");
            Results.Add(item);
            // Opens on the member the caret is in: the last one to begin around it is the innermost.
            if (query.Length == 0 && entry.Start <= outline.Caret && entry.End >= outline.Caret && (around is null || entry.Start >= around.Start))
            {
                around = entry;
                Selected = item;
            }
        }
        Selected ??= Results.FirstOrDefault();
    }

    private async Task LoadOutlineAsync(CancellationToken token)
    {
        try
        {
            var outline = await _host.GetOutlineAsync(token);
            if (token.IsCancellationRequested || !IsOpen) return;
            (_outline, _outlineKnown) = (outline, true);
            if (outline is null) _host.ReportStatus("File structure is available in C# and XAML files");
            Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) _host.ReportStatus("File structure: " + ex.Message);
        }
    }

    private static int? Best(int? first, int? second) => first == null ? second : second == null ? first : Math.Max(first.Value, second.Value);

    /// <summary>Case-insensitive subsequence match favouring prefixes, word starts and runs; null when absent.</summary>
    internal static int? FuzzyScore(string candidate, string query)
    {
        if (query.Length == 0) return 0;
        int score = 0, matched = 0, previous = -2;
        for (var i = 0; i < candidate.Length && matched < query.Length; i++)
        {
            if (char.ToLowerInvariant(candidate[i]) != char.ToLowerInvariant(query[matched])) continue;
            var wordStart = i == 0 || !char.IsLetterOrDigit(candidate[i - 1]) || (char.IsUpper(candidate[i]) && char.IsLower(candidate[i - 1]));
            score += 1 + (wordStart ? 8 : 0) + (i == previous + 1 ? 5 : 0);
            previous = i;
            matched++;
        }
        if (matched < query.Length) return null;
        if (candidate.StartsWith(query, IgnoreCase)) score += 30;
        else if (candidate.Contains(query, IgnoreCase)) score += 14;
        return score - candidate.Length / 10;
    }

    public void Dispose()
    {
        _symbolSearch?.Cancel();
        _symbolSearch?.Dispose();
        _symbolSearch = null;
    }
}

using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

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
}

/// <summary>The declarations of the file at <paramref name="Path"/> and where its caret is.</summary>
public sealed record DocumentOutline(string Path, int Caret, IReadOnlyList<OutlineEntry> Entries);

public enum PaletteMode { Files, Recent, Commands, Symbols, Outline, Locations }

/// <summary>
/// The unified palette: files by name, <c>#</c> for types and members across the solution, <c>@</c> for those of the active
/// file, <c>&gt;</c> for commands. It also opens on the files used last.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject, IDisposable
{
    private const int MaximumResults = 80, MaximumOutline = 1000;
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    private readonly ICommandPaletteHost _host;
    private CancellationTokenSource? _symbolSearch;
    // Asked for once each time the palette opens: while it is open, the file behind it does not change.
    private DocumentOutline? _outline;
    private bool _outlineKnown;
    private bool _recentOnly, _opening;
    // Recent locations is a list of its own: no prefix leads to it, and typing filters it.
    private bool _locationsOnly;

    public CommandPaletteViewModel(ICommandPaletteHost host) => _host = host;

    public ObservableCollection<PaletteEntry> Results { get; } = [];
    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial bool IsOpen { get; set; }
    partial void OnIsOpenChanged(bool value) => _host.PaletteOpenChanged();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCommandMode), nameof(ModeLabel), nameof(Placeholder))] public partial PaletteMode Mode { get; set; }
    public bool IsCommandMode => Mode == PaletteMode.Commands;
    public string ModeLabel => Mode switch
    {
        PaletteMode.Commands => "Commands", PaletteMode.Symbols => "Symbols", PaletteMode.Outline => "File structure", PaletteMode.Recent => "Recent files", PaletteMode.Locations => "Recent locations", _ => "Files"
    };
    [ObservableProperty] public partial PaletteEntry? Selected { get; set; }
    public string Placeholder => Mode switch
    {
        PaletteMode.Commands => "Type a command name",
        PaletteMode.Recent => "Go to a file used recently",
        PaletteMode.Locations => "Go to a place edited or visited recently",
        _ => "Go to file by name — # for a type or member, @ for this file's members, > to run a command"
    };
    partial void OnQueryChanged(string value) { if (!_opening) Refresh(); }

    public void OpenFiles() => Open("");
    /// <summary>Opens on the command list; a query such as <c>"&gt; Snippet: "</c> narrows it at once.</summary>
    public void OpenCommands(string query = ">") => Open(query);
    public void OpenSymbols() => Open("#");
    public void OpenOutline() => Open("@");
    public void OpenRecent() => Open("", recentOnly: true);
    public void OpenLocations() => Open("", locationsOnly: true);
    private void Open(string query, bool recentOnly = false, bool locationsOnly = false)
    {
        _recentOnly = recentOnly; _locationsOnly = locationsOnly;
        (_outline, _outlineKnown) = (null, false);
        // The list is made once, when both the query and the mode are set.
        _opening = true;
        try { Query = query; IsOpen = true; }
        finally { _opening = false; }
        Refresh();
    }

    [RelayCommand] private void Close() => IsOpen = false;
    [RelayCommand] private Task ExecuteAsync() => _host.GuardAsync(async () => { var entry = Selected; if (entry == null) return; IsOpen = false; await entry.Execute(); });
    [RelayCommand] private void Next() => Move(1);
    [RelayCommand] private void Previous() => Move(-1);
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
        if (_locationsOnly) { Mode = PaletteMode.Locations; RefreshLocations(query.Trim()); return; }
        Mode = query.Length == 0 ? _recentOnly ? PaletteMode.Recent : PaletteMode.Files : query[0] switch
        {
            '>' => PaletteMode.Commands, '#' => PaletteMode.Symbols, '@' => PaletteMode.Outline, _ => _recentOnly ? PaletteMode.Recent : PaletteMode.Files
        };
        if (Mode is PaletteMode.Commands or PaletteMode.Symbols or PaletteMode.Outline) query = query[1..].Trim();
        if (Mode == PaletteMode.Symbols) { RefreshSymbols(query); return; }
        _symbolSearch?.Cancel();
        if (Mode == PaletteMode.Outline) { RefreshOutline(query); return; }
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
                .Where(x => x.score != null).OrderByDescending(x => x.score).Select(x => _host.FileEntry(x.path));
        }
        else
        {
            var root = _host.WorkspaceRoot;
            results = query.Length == 0
                ? _host.OpenDocumentPaths.Reverse().Concat(_host.WorkspaceFiles).Distinct(StringComparer.OrdinalIgnoreCase).Select(_host.FileEntry)
                : _host.OpenDocumentPaths.Reverse().Select(path => Names(path, root)).Concat(WorkspaceFileNames(root))
                .DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .Select(file => (path: file.Path, score: Best(FuzzyScore(file.Name, query), FuzzyScore(file.Relative, query) - 20)))
                .Where(x => x.score != null).OrderByDescending(x => x.score).ThenBy(x => x.path.Length).Select(x => _host.FileEntry(x.path));
        }
        foreach (var entry in results.Take(MaximumResults)) Results.Add(entry);
        Selected = Results.FirstOrDefault();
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
        _symbolSearch?.Cancel(); _symbolSearch?.Dispose();
        _symbolSearch = new();
        Results.Clear(); Selected = null;
        if (query.Length == 0) return;
        SearchSymbolsAsync(query, _symbolSearch.Token).Forget();
    }
    private async Task SearchSymbolsAsync(string query, CancellationToken token)
    {
        try
        {
            await Task.Delay(150, token); // Coalesce keystrokes into one worker query.
            if (!_host.IsSymbolSearchAvailable) { _host.ReportStatus("Symbol search needs the language worker. Open a solution or restart the language service."); return; }
            var results = await _host.SearchSymbolsAsync(query, token);
            if (token.IsCancellationRequested || !IsOpen) return;
            Results.Clear();
            foreach (var result in results) Results.Add(SymbolEntry(result));
            Selected = Results.FirstOrDefault();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) _host.ReportStatus("Symbol search: " + ex.Message); }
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
        if (!_outlineKnown) { _symbolSearch?.Dispose(); _symbolSearch = new(); LoadOutlineAsync(_symbolSearch.Token).Forget(); return; }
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
            if (query.Length == 0 && entry.Start <= outline.Caret && entry.End >= outline.Caret && (around is null || entry.Start >= around.Start)) { around = entry; Selected = item; }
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
        catch (Exception ex) { if (!token.IsCancellationRequested) _host.ReportStatus("File structure: " + ex.Message); }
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
            previous = i; matched++;
        }
        if (matched < query.Length) return null;
        if (candidate.StartsWith(query, IgnoreCase)) score += 30;
        else if (candidate.Contains(query, IgnoreCase)) score += 14;
        return score - candidate.Length / 10;
    }

    public void Dispose() { _symbolSearch?.Cancel(); _symbolSearch?.Dispose(); _symbolSearch = null; }
}

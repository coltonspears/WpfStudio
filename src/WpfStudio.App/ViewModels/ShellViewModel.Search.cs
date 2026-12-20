using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Search;

namespace WpfStudio.App.ViewModels;

/// <summary>Which files Find in workspace looks in.</summary>
public enum SearchScope { Workspace, Project, Folder, OpenFiles }

/// <summary>A scope as the Search pane's dropdown shows it.</summary>
public sealed record SearchScopeChoice(SearchScope Scope, string Label, string Detail);

/// <summary>A query, include or exclude box value used before in a workspace, most recent first.</summary>
public sealed record SearchHistoryItem(string Box, string Text);

/// <summary>
/// Find in workspace, and the one list every search and symbol query publishes its places to: each row is the line of
/// code that was found, rows are grouped under their file, and a line above says what the list is. A text search reads
/// files on several threads and fills the list as files finish; the files it looks in can be narrowed by scope and by
/// include and exclude globs.
/// </summary>
public sealed partial class ShellViewModel
{
    internal const int SearchResultLimit = 2000;
    private const int SearchHistoryLength = 20;
    private static readonly string[] SearchedExtensions = [".cs", ".xaml", ".json", ".xml", ".sql", ".csproj", ".sln", ".slnx", ".props", ".targets", ".config", ".md"];

    /// <summary>What the results are: "12 references to Count in 3 files".</summary>
    [ObservableProperty]
    public partial string SearchResultsTitle { get; set; } = "";

    [ObservableProperty]
    public partial bool SearchMatchCase { get; set; }

    [ObservableProperty]
    public partial bool SearchWholeWord { get; set; }

    [ObservableProperty]
    public partial bool SearchUseRegex { get; set; }

    /// <summary>Globs of the files to search, such as <c>*.cs, *.xaml</c>; blank means the usual source files.</summary>
    [ObservableProperty]
    public partial string SearchInclude { get; set; } = "";

    /// <summary>Globs of the files to leave out, such as <c>**/Generated/**</c>.</summary>
    [ObservableProperty]
    public partial string SearchExclude { get; set; } = "";

    [ObservableProperty]
    public partial SearchScope SearchScope { get; set; }

    /// <summary>The second row of the Search pane, with the scope and the include and exclude boxes.</summary>
    [ObservableProperty]
    public partial bool IsSearchFiltersShown { get; set; }

    /// <summary>True while a text search runs; the list fills as it goes.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    public IReadOnlyList<SearchScopeChoice> SearchScopes { get; } =
    [
        new(SearchScope.Workspace, "Entire workspace", "Every source file of the open solution or folder"),
        new(SearchScope.Project, "Current project", "The project of the file in front"),
        new(SearchScope.Folder, "Current folder", "The folder of the file in front, and the folders in it"),
        new(SearchScope.OpenFiles, "Open files", "The files open in tabs")
    ];

    /// <summary>Queries searched for in this workspace, most recent first.</summary>
    public ObservableCollection<string> SearchHistory { get; } = [];
    /// <summary>Include globs used in this workspace, then useful ones.</summary>
    public ObservableCollection<string> SearchIncludeChoices { get; } = [.. IncludePresets];
    public ObservableCollection<string> SearchExcludeChoices { get; } = [.. ExcludePresets];
    private static readonly string[] IncludePresets = ["*.cs", "*.xaml", "*.cs, *.xaml", "*.csproj, *.props, *.targets"];
    private static readonly string[] ExcludePresets = ["**/Generated/**", "*.g.cs, *.Designer.cs", "**/Migrations/**"];

    /// <summary>The text search the list shows now, which Replace works from. Null when the list shows something else.</summary>
    private TextSearchRun? _textSearch;
    private int _searchGeneration;
    private WorkspaceStateStore<SearchHistoryItem>? _searchHistoryStore;
    private string? _searchHistoryWorkspace;

    /// <summary>
    /// A finished or running text search: what it looked for, and per file what it found and the text it found it in, so
    /// a replace knows which matches the user saw and whether the file has changed since.
    /// </summary>
    private sealed record TextSearchRun(string Query, Regex Pattern, bool UseRegex, Dictionary<string, FileMatches> Files);

    /// <summary>True when the list shows the matches of a text search, rather than references or nothing.</summary>
    public bool IsTextSearchShown => _textSearch is not null;

    /// <summary>The list now shows another text search's matches, or none: what Replace can do has changed.</summary>
    private void NotifyReplaceAvailable()
    {
        OnPropertyChanged(nameof(IsTextSearchShown));
        ReplaceAvailabilityChanged();
    }

    partial void ReplaceAvailabilityChanged();
    /// <summary>The list now shows something else: what led to an earlier list no longer applies.</summary>
    partial void ResultsShown();

    [RelayCommand]
    private void ToggleSearchFilters() => IsSearchFiltersShown = !IsSearchFiltersShown;

    /// <summary>Replaces the results list. <paramref name="title"/> says what they are; the count of files is added to it.</summary>
    private void ShowResults(string title, IEnumerable<NavigationResult> results, bool reveal = true)
    {
        // Another list replaces the text search's matches, and with them what Replace would change.
        _textSearch = null;
        _searchGeneration++;
        IsSearching = false;
        NotifyReplaceAvailable();
        ResultsShown();
        SearchResults.ReplaceAll(results.Select(result => result.Folder.Length > 0 ? result : result with { Folder = RelativeDirectory(result.Path) }));
        int files = SearchResults.Select(result => result.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        SearchResultsTitle = SearchResults.Count == 0 ? title : title + (files == 1 ? " in 1 file" : $" in {files} files");
        if (reveal) ToolRequested?.Invoke(Workbenches.Search);
    }

    /// <summary>A row for a place the language worker found: the line of code it is on, with the found name marked.</summary>
    private static NavigationResult ResultFor(SourceLocation location, string fallback)
    {
        var result = new NavigationResult(location.Path, location.Line, location.Column, location.DisplayText ?? fallback,
            location.Start, location.ExpectedTextHash, location.ProjectPath, location.ProjectName);
        return location.LineText is { } line && !string.IsNullOrWhiteSpace(line) ? result.WithLine(line, location.Column - 1, location.Length) : result;
    }

    private static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SearchAsync(CancellationToken token)
    {
        await GuardAsync(async () =>
        {
            var query = SearchQuery;
            if (string.IsNullOrWhiteSpace(query)) return;
            Regex pattern;
            try
            {
                pattern = SearchPattern(query, SearchMatchCase, SearchWholeWord, SearchUseRegex);
            }
            catch (ArgumentException exception)
            {
                Status = "The search pattern is not a valid regular expression: " + exception.Message;
                return;
            }
            if (SearchFiles() is not { } files) return;
            var workspace = Workspace;
            await RememberSearchAsync(query);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
            var searchToken = linked.Token;
            var generation = ++_searchGeneration;
            var run = _textSearch = new TextSearchRun(query, pattern, SearchUseRegex, new(StringComparer.OrdinalIgnoreCase));
            NotifyReplaceAvailable();
            SearchResults.Clear();
            ResultsShown();
            SearchResultsTitle = $"Searching for “{query}”…";
            IsSearching = true;
            ToolRequested?.Invoke(Workbenches.Search);
            var buffers = _store.Documents.ToDictionary(document => document.Path, document => document.Content, StringComparer.OrdinalIgnoreCase);
            // Batches arrive on worker threads; the list takes them on the UI thread, one update for however many are waiting.
            var arrived = new ConcurrentQueue<FileMatches>();
            var rows = new List<NavigationResult>();
            int pending = 0, matches = 0;
            void Drain()
            {
                Volatile.Write(ref pending, 0);
                if (generation != _searchGeneration || _disposed) return;
                bool added = false;
                while (arrived.TryDequeue(out var file))
                {
                    run.Files[file.Path] = file;
                    matches += file.MatchCount;
                    added = true;
                    var folder = RelativeDirectory(file.Path);
                    rows.AddRange(file.Lines.Select(line => RowFor(line) with { Folder = folder }));
                }
                if (!added) return;
                SearchResults.ReplaceAll(rows);
                SearchResultsTitle = $"Searching for “{query}”… {Count(matches, "match", "matches")} so far";
            }
            // Text every match contains lets files without it be passed over without running the expression on each line.
            var literal = SearchUseRegex || !query.All(char.IsAscii) ? null : query;
            TextSearchSummary summary;
            try
            {
                summary = await TextSearch.SearchAsync(files, buffers, pattern, SearchResultLimit, batch =>
                {
                    foreach (var file in batch) arrived.Enqueue(file);
                    if (Interlocked.Exchange(ref pending, 1) == 0) _dispatcher.Post(Drain);
                }, searchToken, literal, SearchMatchCase);
            }
            catch (OperationCanceledException) when (generation == _searchGeneration && !_disposed)
            {
                Drain();
                IsSearching = false;
                SearchResultsTitle = $"{Count(matches, "match", "matches")} for “{query}” before the search was cancelled";
                Status = "Search cancelled";
                return;
            }
            finally
            {
                if (generation == _searchGeneration) IsSearching = false;
            }
            if (_disposed || generation != _searchGeneration || !ReferenceEquals(workspace, Workspace)) return;
            Drain();
            SearchResultsTitle = SearchTitle(query, summary, run.Files.Count);
            Status = summary.Lines == 0 ? $"No match for “{query}” in {Count(summary.FilesSearched, "file", "files")}" + Skipped(summary)
                : SearchResultsTitle + $" ({summary.Elapsed.TotalSeconds:0.00} s)" + Skipped(summary);
        });
    }

    /// <summary>"14 matches on 12 lines for “Save” in 5 files (the first 2000 lines)".</summary>
    private static string SearchTitle(string query, TextSearchSummary summary, int files)
    {
        var title = Count(summary.Matches, "match", "matches") + (summary.Matches != summary.Lines ? " on " + Count(summary.Lines, "line", "lines") : "") + $" for “{query}”";
        if (summary.Lines > 0) title += files == 1 ? " in 1 file" : $" in {files} files";
        return title + (summary.LimitReached ? $" (the first {SearchResultLimit} lines; narrow the search to see the rest)" : "");
    }

    private static string Skipped(TextSearchSummary summary)
    {
        var parts = new List<string>();
        if (summary.SkippedLarge > 0) parts.Add(Count(summary.SkippedLarge, "file", "files") + $" over {TextSearch.MaximumFileLength / (1024 * 1024)} MB");
        if (summary.SkippedBinary > 0) parts.Add(Count(summary.SkippedBinary, "binary file", "binary files"));
        if (summary.Unreadable > 0) parts.Add(Count(summary.Unreadable, "file", "files") + " that could not be read");
        return parts.Count == 0 ? "" : ". Skipped " + string.Join(", ", parts);
    }

    /// <summary>A row of the list for a line a text search found: the line, with its first match marked.</summary>
    private static NavigationResult RowFor(LineMatch line)
    {
        var first = line.First;
        return new NavigationResult(line.Path, line.Line, first.Start + 1, line.Text, line.LineStart + first.Start).WithLine(line.Text, first.Start, first.Length);
    }

    /// <summary>
    /// The files the scope and the include and exclude boxes leave, never anything in bin or obj. Null, with the reason in
    /// the status bar, when the scope needs a file in front and there is none, or a glob cannot be read.
    /// </summary>
    private IReadOnlyList<string>? SearchFiles()
    {
        GlobFilter filter;
        try
        {
            filter = GlobFilter.Parse(SearchInclude, SearchExclude);
        }
        catch (ArgumentException exception)
        {
            Status = "A file pattern cannot be read: " + exception.Message;
            return null;
        }
        var root = WorkspaceRoot;
        IEnumerable<string> candidates;
        switch (SearchScope)
        {
            case SearchScope.OpenFiles:
                candidates = Documents.Select(document => document.State.Path);
                break;
            case SearchScope.Folder:
                if (ActiveDocument is not { } inFolder)
                {
                    Status = "Open a file to search its folder";
                    return null;
                }
                var folder = Path.GetDirectoryName(inFolder.State.Path) ?? "";
                candidates = _allFiles.Where(path => IsUnder(path, folder));
                break;
            case SearchScope.Project:
                if (ActiveDocument is not { } inProject)
                {
                    Status = "Open a file of the project to search it";
                    return null;
                }
                var project = Projects.Where(candidate => candidate.Files.Any(file => file.Path.Equals(inProject.State.Path, StringComparison.OrdinalIgnoreCase))
                        || IsUnder(inProject.State.Path, Path.GetDirectoryName(candidate.ProjectPath) ?? ""))
                    .OrderByDescending(candidate => candidate.ProjectPath.Length).FirstOrDefault();
                if (project is null)
                {
                    Status = $"{inProject.FileName} is not in a project of this workspace";
                    return null;
                }
                var projectFolder = Path.GetDirectoryName(project.ProjectPath) ?? "";
                candidates = _allFiles.Where(path => IsUnder(path, projectFolder)).Concat(project.Files.Where(file => !file.IsGenerated).Select(file => file.Path)).Append(project.ProjectPath);
                break;
            default:
                candidates = _allFiles;
                break;
        }
        return candidates.Where(path =>
        {
            var relative = root.Length > 0 && IsUnder(path, root) ? Path.GetRelativePath(root, path) : Path.GetFileName(path);
            if (IsBuildOutput(relative)) return false;
            // Without include globs, the usual source files; with them, whatever they name.
            if (SearchInclude.Trim().Length == 0 && !SearchedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return false;
            return filter.Matches(relative);
        }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsUnder(string path, string folder) => folder.Length > 0
        && path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildOutput(string relativePath) => relativePath.Split(['/', '\\']).SkipLast(1)
        .Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ Search history, per workspace

    private WorkspaceStateStore<SearchHistoryItem> SearchHistoryStore => _searchHistoryStore ??= new("search-history", _paths.DataDirectory);

    /// <summary>Fills the query, include and exclude lists with what was used in this workspace, once per workspace.</summary>
    private async Task LoadSearchHistoryAsync()
    {
        var workspace = Workspace?.Path;
        if (workspace is null || string.Equals(workspace, _searchHistoryWorkspace, StringComparison.OrdinalIgnoreCase)) return;
        _searchHistoryWorkspace = workspace;
        var items = await SearchHistoryStore.LoadAsync(workspace, _lifetime.Token);
        if (!string.Equals(Workspace?.Path, workspace, StringComparison.OrdinalIgnoreCase)) return;
        SearchHistory.Clear();
        foreach (var item in items.Where(item => item.Box == "query").Take(SearchHistoryLength)) SearchHistory.Add(item.Text);
        Refill(SearchIncludeChoices, items.Where(item => item.Box == "include").Select(item => item.Text), IncludePresets);
        Refill(SearchExcludeChoices, items.Where(item => item.Box == "exclude").Select(item => item.Text), ExcludePresets);
    }

    private static void Refill(ObservableCollection<string> choices, IEnumerable<string> recent, IEnumerable<string> presets)
    {
        var values = recent.Concat(presets).Distinct(StringComparer.OrdinalIgnoreCase).Take(SearchHistoryLength).ToArray();
        if (choices.SequenceEqual(values)) return;
        choices.Clear();
        foreach (var value in values) choices.Add(value);
    }

    /// <summary>Puts the query and the globs used at the top of their lists and saves them for this workspace.</summary>
    private async Task RememberSearchAsync(string query)
    {
        await LoadSearchHistoryAsync();
        // An editable ComboBox clears its text when the item it shows moves, so the values are read before the lists change.
        var (include, exclude) = (SearchInclude.Trim(), SearchExclude.Trim());
        MoveToTop(SearchHistory, query.Trim());
        if (include.Length > 0) MoveToTop(SearchIncludeChoices, include);
        if (exclude.Length > 0) MoveToTop(SearchExcludeChoices, exclude);
        (SearchQuery, SearchInclude, SearchExclude) = (query, include, exclude);
        if (Workspace?.Path is not { } workspace) return;
        var items = SearchHistory.Select(text => new SearchHistoryItem("query", text))
            .Concat(SearchIncludeChoices.Except(IncludePresets).Select(text => new SearchHistoryItem("include", text)))
            .Concat(SearchExcludeChoices.Except(ExcludePresets).Select(text => new SearchHistoryItem("exclude", text)));
        try
        {
            await SearchHistoryStore.SaveAsync(workspace, items.ToArray(), _lifetime.Token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Search history was not saved");
        }
    }

    private static void MoveToTop(ObservableCollection<string> list, string value)
    {
        if (value.Length == 0) return;
        var index = list.IndexOf(value);
        if (index == 0) return;
        if (index > 0) list.Move(index, 0); else list.Insert(0, value);
        while (list.Count > SearchHistoryLength) list.RemoveAt(list.Count - 1);
    }

    /// <summary>The expression a search runs: the text as typed unless it is a regular expression, optionally as a whole word.</summary>
    internal static Regex SearchPattern(string query, bool matchCase, bool wholeWord, bool useRegex)
    {
        var expression = useRegex ? query : Regex.Escape(query);
        // \b only matches beside a word character, so it is added only on the sides where the text has one.
        if (wholeWord) expression = (WordStarts(query) || useRegex ? @"\b" : "") + "(?:" + expression + ")" + (WordEnds(query) || useRegex ? @"\b" : "");
        return new Regex(expression, RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase), TimeSpan.FromSeconds(2));
        static bool WordStarts(string text) => text.Length > 0 && (char.IsLetterOrDigit(text[0]) || text[0] == '_');
        static bool WordEnds(string text) => text.Length > 0 && (char.IsLetterOrDigit(text[^1]) || text[^1] == '_');
    }

    /// <summary>One result for each line of a file that matches, marking the line's first match.</summary>
    internal static void FindIn(string path, string text, Regex pattern, List<NavigationResult> found) =>
        found.AddRange(TextSearch.FindIn(path, text, pattern, SearchResultLimit - found.Count).Select(RowFor));
}

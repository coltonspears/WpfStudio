using System.Collections;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.StructuralSearch;

/// <summary>What structural search needs from the shell: the worker, the file in front, navigation, the change review and storage.</summary>
public interface IStructuralSearchHost
{
    WorkspaceSnapshot? Workspace { get; }
    CancellationToken Lifetime { get; }
    bool IsLanguageServiceConnected { get; }
    /// <summary>The C# file in front, if any, and the project it belongs to.</summary>
    string? ActiveCSharpPath { get; }
    string? ActiveProjectPath { get; }
    Task<StructuralSearchResult> FindStructuralAsync(StructuralSearchRequest request, CancellationToken token);
    Task<StructuralSearchReplaceResult> ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken token);
    /// <summary>Gives the worker the editors' text and files changed on disk; returns a note when some could not be read yet.</summary>
    Task<string?> SynchronizeAsync(CancellationToken token);
    /// <summary>Shows the change review and applies the edit when the user accepts it.</summary>
    Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult edit);
    Task NavigateAsync(string path, int line, int column);
    Task<IReadOnlyList<StructuralSearchSavedSearch>> LoadSearchesAsync(string workspacePath, CancellationToken token);
    Task SaveSearchesAsync(string workspacePath, IReadOnlyList<StructuralSearchSavedSearch> searches, CancellationToken token);
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void StructuralSearchOverlayChanged();
}

/// <summary>Which files a structural search looks in.</summary>
public enum StructuralSearchScope { CurrentFile, CurrentProject, WholeSolution }

public sealed record StructuralSearchScopeChoice(StructuralSearchScope Scope, string Label);
public sealed record StructuralSearchKindChoice(StructuralSearchPlaceholderKind Kind, string Label);
public sealed record StructuralSearchLiteralChoice(StructuralSearchLiteral Literal, string Label);

/// <summary>A search kept for the workspace. The one without a name is the last search, restored when the overlay opens.</summary>
public sealed record StructuralSearchSavedSearch(string Name, string Pattern, string? Replacement, StructuralSearchScope Scope,
    IReadOnlyList<StructuralSearchPlaceholder>? Placeholders);

/// <summary>A ready-made search the Examples dropdown fills the boxes with.</summary>
public sealed record StructuralSearchExample(string Title, string Pattern, string? Replacement, IReadOnlyList<StructuralSearchPlaceholder>? Placeholders = null)
{
    public override string ToString() => Title;
}

/// <summary>One placeholder in the table: what it stands for, chosen among what is possible where it stands, and its constraints.</summary>
public sealed partial class StructuralSearchPlaceholderRow : ObservableObject
{
    private static readonly IReadOnlyDictionary<StructuralSearchPlaceholderKind, StructuralSearchKindChoice> Labels = new[]
    {
        new StructuralSearchKindChoice(StructuralSearchPlaceholderKind.Expression, "Expression"),
        new StructuralSearchKindChoice(StructuralSearchPlaceholderKind.Identifier, "Identifier"),
        new StructuralSearchKindChoice(StructuralSearchPlaceholderKind.Type, "Type"),
        new StructuralSearchKindChoice(StructuralSearchPlaceholderKind.Arguments, "Arguments (zero or more)"),
        new StructuralSearchKindChoice(StructuralSearchPlaceholderKind.Statements, "Statements (zero or more)")
    }.ToDictionary(choice => choice.Kind);

    public static IReadOnlyList<StructuralSearchLiteralChoice> LiteralChoices { get; } =
        [new(StructuralSearchLiteral.Any, "Any code"), new(StructuralSearchLiteral.LiteralOnly, "Literals only"), new(StructuralSearchLiteral.NotLiteral, "Not a literal")];

    private readonly Action _changed;

    public StructuralSearchPlaceholderRow(string name, Action changed)
    {
        Name = name;
        _changed = changed;
        Literal = LiteralChoices[0];
    }

    public string Name { get; }
    public string Display => "$" + Name + "$";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoice))]
    public partial IReadOnlyList<StructuralSearchKindChoice> Kinds { get; private set; } = [];

    /// <summary>More than one thing can stand where the placeholder stands, so the dropdown offers a choice.</summary>
    public bool HasChoice => Kinds.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpression))]
    public partial StructuralSearchKindChoice? Kind { get; set; }

    /// <summary>Only an expression can be constrained by its type or by being a literal.</summary>
    public bool IsExpression => Kind?.Kind == StructuralSearchPlaceholderKind.Expression;

    [ObservableProperty]
    public partial bool InReplacement { get; set; }

    /// <summary>A regular expression the bound text must match; empty for none.</summary>
    [ObservableProperty]
    public partial string TextPattern { get; set; } = "";

    [ObservableProperty]
    public partial string? TextPatternError { get; private set; }

    /// <summary>A type the expression's type must be or derive from; empty for none.</summary>
    [ObservableProperty]
    public partial string TypeName { get; set; } = "";

    [ObservableProperty]
    public partial string? TypeStatus { get; set; }

    [ObservableProperty]
    public partial bool TypeResolved { get; set; }

    [ObservableProperty]
    public partial StructuralSearchLiteralChoice Literal { get; set; }

    /// <summary>Set while the table is filled from an analysis, so the change does not ask for another.</summary>
    internal bool Applying { get; set; }

    internal void SetKinds(IReadOnlyList<StructuralSearchPlaceholderKind> possible, StructuralSearchPlaceholderKind kind)
    {
        if (!Kinds.Select(choice => choice.Kind).SequenceEqual(possible)) Kinds = [.. possible.Select(item => Labels[item])];
        if (Kind?.Kind != kind) Kind = Kinds.FirstOrDefault(choice => choice.Kind == kind);
    }

    partial void OnKindChanged(StructuralSearchKindChoice? value)
    {
        if (!Applying) _changed();
    }

    partial void OnTypeNameChanged(string value)
    {
        if (!Applying) _changed();
    }

    partial void OnTextPatternChanged(string value)
    {
        // Checked as typed: the worker would refuse the search with the same message.
        if (value.Length == 0)
        {
            TextPatternError = null;
            return;
        }
        try
        {
            _ = new Regex(value, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
            TextPatternError = null;
        }
        catch (ArgumentException exception)
        {
            TextPatternError = exception.Message;
        }
    }

    internal StructuralSearchPlaceholder ToContract() => new(Name, Kind?.Kind ?? StructuralSearchPlaceholderKind.Expression,
        TextPattern.Length == 0 ? null : TextPattern, IsExpression && TypeName.Trim().Length > 0 ? TypeName.Trim() : null, IsExpression ? Literal.Literal : StructuralSearchLiteral.Any);

    internal void Restore(StructuralSearchPlaceholder saved)
    {
        Applying = true;
        try
        {
            if (Kinds.FirstOrDefault(choice => choice.Kind == saved.Kind) is { } kind) Kind = kind;
            TextPattern = saved.TextPattern ?? "";
            TypeName = saved.TypeName ?? "";
            Literal = LiteralChoices.FirstOrDefault(choice => choice.Literal == saved.Literal) ?? LiteralChoices[0];
        }
        finally
        {
            Applying = false;
        }
    }
}

/// <summary>One match in the results: its file, line, the matched code and what each placeholder bound to.</summary>
public sealed class StructuralSearchResultRow(StructuralSearchMatch match, string folder)
{
    public StructuralSearchMatch Match { get; } = match;
    public string Path => Match.Path;
    public string FileName => System.IO.Path.GetFileName(Match.Path);
    public string Folder { get; } = folder;
    public int Line => Match.Line;
    public string Text => Match.Text;
    public string ProjectName => Match.ProjectName ?? "";
    public string Bindings { get; } = string.Join("   ", match.Bindings.Select(binding => $"${binding.Name}$ = {(binding.Text.Length == 0 ? "(nothing)" : binding.Text)}"));
}

/// <summary>
/// Edit > Structural search and replace…: a pattern of C# with placeholders, a table of what each placeholder stands for, a
/// scope, the matches grouped by file, and a replace that goes through the change review. The worker does the reading,
/// matching and rewriting; this keeps the overlay's state, which stays when the overlay closes to open a match.
/// </summary>
public sealed partial class StructuralSearchViewModel : ObservableObject
{
    internal const int ResultLimit = 2000;
    internal const int SavedLimit = 20;
    private readonly IStructuralSearchHost _host;
    private CancellationTokenSource? _analysis;
    private long _analysisGeneration, _searchGeneration;
    private string? _loadedWorkspace;
    private readonly Dictionary<string, StructuralSearchPlaceholder> _pending = new(StringComparer.Ordinal);
    private bool _applyingExample;
    /// <summary>What the listed results were searched with; a replace works from it.</summary>
    private StructuralSearchRequest? _searched;

    public StructuralSearchViewModel(IStructuralSearchHost host) => _host = host;

    public static IReadOnlyList<StructuralSearchScopeChoice> Scopes { get; } =
        [new(StructuralSearchScope.CurrentFile, "Current file"), new(StructuralSearchScope.CurrentProject, "Current project"), new(StructuralSearchScope.WholeSolution, "Whole solution")];

    public static IReadOnlyList<StructuralSearchExample> Examples { get; } =
    [
        new("x == null  →  x is null", "$x$ == null", "$x$ is null"),
        new("x != null ? x : y  →  x ?? y", "$x$ != null ? $x$ : $y$", "$x$ ?? $y$"),
        new("if (c) return true; else return false;  →  return c;", "if ($c$) return true; else return false;", "return $c$;"),
        new("s.Count() > 0  →  s.Any()", "$s$.Count() > 0", "$s$.Any()"),
        new("Every string.Format call", "string.Format($args$)", null),
        new("Every Console.WriteLine call", "Console.WriteLine($args$)", null),
        new("Blocking .Result on a task", "$x$.Result", null, [new("x", StructuralSearchPlaceholderKind.Expression, TypeName: "System.Threading.Tasks.Task")]),
        new("new List<T>()  →  []", "new List<$T$>()", "[]"),
        new("Empty catch of Exception", "catch (Exception $e$) { }", null),
        new("async void methods", "async void $m$($args$) { $body$ }", null)
    ];

    // ------------------------------------------------------------------ the overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.StructuralSearchOverlayChanged();

    [RelayCommand]
    private async Task OpenAsync()
    {
        IsOpen = true;
        if (_host.Workspace?.Path is { } workspace && !string.Equals(workspace, _loadedWorkspace, StringComparison.OrdinalIgnoreCase))
        {
            _loadedWorkspace = workspace;
            await LoadSavedAsync(workspace);
        }
        if (Pattern.Length != 0 && Placeholders.Count == 0) ScheduleAnalysis(TimeSpan.Zero);
    }

    [RelayCommand]
    private void Close()
    {
        if (IsSearching) FindCancelCommand.Execute(null);
        IsOpen = false;
    }

    // ------------------------------------------------------------------ pattern, replacement and placeholders

    [ObservableProperty]
    public partial string Pattern { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReplaceAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReplaceSelectedCommand))]
    public partial string Replacement { get; set; } = "";

    /// <summary>What the pattern was read as, or why it could not be read.</summary>
    [ObservableProperty]
    public partial string PatternStatus { get; private set; } = "Write C# with $name$ where anything may stand, such as $x$ == null.";

    [ObservableProperty]
    public partial bool PatternFailed { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReplaceAllCommand), nameof(ReplaceSelectedCommand))]
    public partial string? ReplacementError { get; private set; }

    public ObservableCollection<StructuralSearchPlaceholderRow> Placeholders { get; } = [];

    [ObservableProperty]
    public partial StructuralSearchScopeChoice Scope { get; set; } = Scopes[2];

    [ObservableProperty]
    public partial StructuralSearchExample? Example { get; set; }

    /// <summary>How long typing pauses before the pattern is read; tests shorten it.</summary>
    internal TimeSpan AnalysisDelay { get; set; } = TimeSpan.FromMilliseconds(300);
    /// <summary>The newest reading of the pattern, which tests wait for.</summary>
    internal Task Analysis { get; private set; } = Task.CompletedTask;

    partial void OnPatternChanged(string value)
    {
        if (!_applyingExample) Example = null;
        ScheduleAnalysis(AnalysisDelay);
    }

    partial void OnReplacementChanged(string value)
    {
        if (!_applyingExample) Example = null;
        ScheduleAnalysis(AnalysisDelay);
    }

    partial void OnExampleChanged(StructuralSearchExample? value)
    {
        if (value is null) return;
        Apply(value.Pattern, value.Replacement, value.Placeholders);
    }

    private void Apply(string pattern, string? replacement, IReadOnlyList<StructuralSearchPlaceholder>? placeholders)
    {
        _pending.Clear();
        foreach (var placeholder in placeholders ?? []) _pending[placeholder.Name] = placeholder;
        // The table is rebuilt for the new pattern; the settings that came with it are taken up as its rows appear.
        Placeholders.Clear();
        _applyingExample = true;
        try
        {
            Pattern = pattern;
            Replacement = replacement ?? "";
        }
        finally
        {
            _applyingExample = false;
        }
    }

    private IReadOnlyList<StructuralSearchPlaceholder> PlaceholderSettings() =>
        [.. Placeholders.Select(row => row.ToContract()), .. _pending.Values.Where(item => Placeholders.All(row => row.Name != item.Name))];

    private void ScheduleAnalysis(TimeSpan delay)
    {
        _analysis?.Cancel();
        var analysis = _analysis = new CancellationTokenSource();
        long generation = ++_analysisGeneration;
        Analysis = AnalyzeAsync(generation, delay, analysis.Token);
        Analysis.Forget(fault => _host.ShowStatus("Reading the pattern failed: " + fault.Message));
    }

    /// <summary>Reads the pattern in the worker once typing pauses: the line under it, the table and the replacement's problems.</summary>
    private async Task AnalyzeAsync(long generation, TimeSpan delay, CancellationToken token)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            if (string.IsNullOrWhiteSpace(Pattern))
            {
                PatternStatus = "Write C# with $name$ where anything may stand, such as $x$ == null.";
                PatternFailed = false;
                ReplacementError = null;
                Placeholders.Clear();
                return;
            }
            if (!_host.IsLanguageServiceConnected)
            {
                PatternStatus = "The pattern is read by the language service, which starts when a solution or project is open.";
                PatternFailed = true;
                return;
            }
            var result = await _host.FindStructuralAsync(new(generation, Pattern, Replacement, PlaceholderSettings(), AnalyzeOnly: true), token);
            if (generation != _analysisGeneration) return;
            ApplyAnalysis(result.Analysis);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void ApplyAnalysis(StructuralSearchAnalysis analysis)
    {
        PatternFailed = analysis.PatternError is not null || analysis.ReadAs is null;
        PatternStatus = analysis.PatternError ?? (analysis.ReadAs is { } readAs ? $"Read as {readAs}." : "The pattern could not be read.");
        ReplacementError = analysis.ReplacementError;
        if (analysis.ReadAs is null) return;
        var rows = new List<StructuralSearchPlaceholderRow>();
        foreach (var info in analysis.Placeholders)
        {
            var row = Placeholders.FirstOrDefault(item => item.Name == info.Name);
            bool created = row is null;
            row ??= new StructuralSearchPlaceholderRow(info.Name, () => ScheduleAnalysis(AnalysisDelay));
            row.Applying = true;
            try
            {
                row.SetKinds(info.Possible, info.Kind);
                row.InReplacement = info.InReplacement;
                row.TypeStatus = info.TypeStatus;
                row.TypeResolved = info.TypeResolved;
            }
            finally
            {
                row.Applying = false;
            }
            if (created && _pending.Remove(info.Name, out var saved))
            {
                row.Restore(saved);
                // The saved kind or type changes what the worker answers: read once more with them.
                if (saved.Kind != info.Kind || saved.TypeName is { Length: > 0 }) ScheduleAnalysis(TimeSpan.Zero);
            }
            rows.Add(row);
        }
        if (!rows.SequenceEqual(Placeholders))
        {
            Placeholders.Clear();
            foreach (var row in rows) Placeholders.Add(row);
        }
    }

    // ------------------------------------------------------------------ find

    public BulkObservableCollection<StructuralSearchResultRow> Results { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReplaceAllCommand), nameof(ReplaceSelectedCommand))]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReplaceAllCommand), nameof(ReplaceSelectedCommand))]
    public partial bool IsReplacing { get; private set; }

    /// <summary>The line above the results: the count as the search goes, then the summary.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>Every match the last search counted, listed or not.</summary>
    [ObservableProperty]
    public partial int Total { get; private set; }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task FindAsync(CancellationToken token)
    {
        if (_host.Workspace is not { } workspace)
        {
            _host.ShowStatus("Open a solution or project to search its code.");
            return;
        }
        if (!_host.IsLanguageServiceConnected)
        {
            Summary = "The language service is not running. Reload the workspace and try again.";
            return;
        }
        if (string.IsNullOrWhiteSpace(Pattern))
        {
            Summary = "Write a pattern to search for.";
            return;
        }
        var targets = Targets(workspace);
        if (targets is null) return;
        long generation = ++_searchGeneration;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _host.Lifetime);
        IsSearching = true;
        Results.Clear();
        Total = 0;
        _searched = null;
        Summary = "Searching…";
        var rows = new List<StructuralSearchResultRow>();
        var seen = new HashSet<(string, int)>();
        int total = 0, searched = 0, skipped = 0, done = 0;
        string? note = null;
        var request = new StructuralSearchRequest(generation, Pattern, Replacement, PlaceholderSettings(), Limit: ResultLimit);
        try
        {
            note = await _host.SynchronizeAsync(linked.Token);
            await SaveLastAsync(workspace.Path);
            foreach (var (path, project) in targets)
            {
                var asked = request with { Path = path, ProjectPath = project, Limit = Math.Max(0, ResultLimit - rows.Count) };
                var result = await _host.FindStructuralAsync(asked, linked.Token);
                if (generation != _searchGeneration) return;
                if (result.Status is { } status)
                {
                    Summary = status;
                    return;
                }
                if (!result.Analysis.CanSearch || result.Analysis.ReplacementError is not null)
                {
                    ApplyAnalysis(result.Analysis);
                    Summary = result.Analysis.PatternError ?? result.Analysis.ReplacementError ?? "The pattern cannot be searched for.";
                    return;
                }
                // A file linked into several projects is listed once.
                foreach (var match in result.Matches)
                    if (seen.Add((match.Path.ToUpperInvariant(), match.Start))) rows.Add(new(match, RelativeFolder(workspace.Path, match.Path)));
                    else total--;
                total += result.Total;
                searched += result.FilesSearched;
                skipped += result.FilesSkipped;
                done++;
                Results.ReplaceAll(rows);
                Total = total;
                if (targets.Count > 1) Summary = $"Searching… {Count(total, "match", "matches")} so far, {done} of {targets.Count} projects searched";
            }
            _searched = request with { Path = targets.Count == 1 ? targets[0].Path : null, ProjectPath = targets.Count == 1 ? targets[0].Project : null, Limit = ResultLimit };
            Summary = Describe(total, rows, searched, skipped, stopped: false) + (note is null ? "" : " " + note);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            if (generation == _searchGeneration) Summary = "Stopped. " + Describe(total, rows, searched, skipped, stopped: true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The worker refused (a model being refreshed, buffers that could not be synchronized): say so and keep what was found.
            if (generation == _searchGeneration) Summary = "The search stopped: " + exception.Message;
        }
        finally
        {
            if (generation == _searchGeneration) IsSearching = false;
        }
    }

    /// <summary>The worker requests the scope takes: the file in front, its project, or each loaded project in turn (so the count shows as it goes).</summary>
    private List<(string? Path, string? Project)>? Targets(WorkspaceSnapshot workspace)
    {
        switch (Scope.Scope)
        {
            case StructuralSearchScope.CurrentFile:
                if (_host.ActiveCSharpPath is { } file) return [(file, null)];
                Summary = "Open a C# file to search it, or choose another scope.";
                return null;
            case StructuralSearchScope.CurrentProject:
                if (_host.ActiveProjectPath is { } project) return [(null, project)];
                Summary = "Open a file of the project to search, or choose another scope.";
                return null;
            default:
                var projects = workspace.Projects.Where(project => project.Files.Any(item => item.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
                    .Select(project => project.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase).Select(project => ((string?)null, (string?)project)).ToList();
                if (projects.Count != 0) return projects;
                Summary = "The loaded projects have no C# files.";
                return null;
        }
    }

    private static string Describe(int total, IReadOnlyCollection<StructuralSearchResultRow> rows, int searched, int skipped, bool stopped)
    {
        int files = rows.Select(row => row.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var quick = skipped == 0 ? "" : $" ({skipped} more passed over by a quick text check)";
        if (total == 0) return $"No matches in {Count(searched, "file", "files")}{quick}.";
        var found = $"{Count(total, "match", "matches")} in {Count(files, "file", "files")}";
        if (rows.Count < total) return $"Showing the first {rows.Count:N0} of {total:N0} matches{(stopped ? " found so far" : "")}. Narrow the pattern or the scope to see the rest; Replace all replaces every one.";
        return found + (stopped ? " found so far." : $", {Count(searched, "file", "files")} searched{quick}.");
    }

    private static string Count(int count, string one, string many) => count == 1 ? "1 " + one : $"{count:N0} {many}";

    private static string RelativeFolder(string workspacePath, string path)
    {
        var root = Path.GetDirectoryName(workspacePath);
        var folder = Path.GetDirectoryName(path) ?? "";
        return root is null ? folder : Path.GetRelativePath(root, folder) is "." ? "" : Path.GetRelativePath(root, folder);
    }

    [RelayCommand]
    private async Task OpenResultAsync(StructuralSearchResultRow? row)
    {
        if (row is null) return;
        // The overlay closes so the code shows; its results stay for when it is opened again.
        IsOpen = false;
        await _host.NavigateAsync(row.Path, row.Match.Line, row.Match.Column);
    }

    // ------------------------------------------------------------------ replace

    private bool CanReplace() => !IsSearching && !IsReplacing && Replacement.Trim().Length != 0 && ReplacementError is null;

    [RelayCommand(CanExecute = nameof(CanReplace))]
    private Task ReplaceAllAsync() => ReplaceAsync(null);

    [RelayCommand(CanExecute = nameof(CanReplace))]
    private Task ReplaceSelectedAsync(IList? selected)
    {
        var rows = selected?.OfType<StructuralSearchResultRow>().ToArray() ?? [];
        if (rows.Length == 0)
        {
            Summary = "Select the matches to replace in the list first (Ctrl+click or Shift+click for several).";
            return Task.CompletedTask;
        }
        return ReplaceAsync(rows);
    }

    /// <summary>
    /// Computes the replacement in the worker and shows it in the change review. Every file is searched again first, so a
    /// file edited since the search is rewritten as it is now. Nothing is written until the review is applied.
    /// </summary>
    private async Task ReplaceAsync(IReadOnlyList<StructuralSearchResultRow>? rows)
    {
        if (_searched is not { } searched)
        {
            Summary = "Find first: the replace works on the matches of a finished search.";
            return;
        }
        if (searched.Pattern != Pattern || !SamePlaceholders(searched.Placeholders, PlaceholderSettings()))
        {
            Summary = "The pattern or its placeholders changed since the search. Find again first.";
            return;
        }
        var targets = rows?.GroupBy(row => row.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new StructuralSearchTarget(group.Key, group.First().Match.FileHash, [.. group.Select(row => row.Match.Key)])).ToArray();
        IsReplacing = true;
        Summary = "Working out the replacement…";
        try
        {
            var note = await _host.SynchronizeAsync(_host.Lifetime);
            var result = await _host.ReplaceStructuralAsync(new(searched with { Replacement = Replacement }, targets), _host.Lifetime);
            if (result.Error is { } error)
            {
                Summary = error;
                return;
            }
            if (result.Edit is not { Documents.Count: > 0 } edit)
            {
                Summary = "Nothing to replace." + (result.Edit?.Warnings is { Count: > 0 } warnings ? " " + string.Join(" ", warnings) : "");
                return;
            }
            int files = edit.Documents.Count;
            var title = $"Structural replace: {Count(result.Replaced, "match", "matches")} in {Count(files, "file", "files")}";
            var notes = note is null ? edit.Warnings : [note, .. edit.Warnings];
            Summary = "Review the replacement…";
            if (!await _host.ReviewAndApplyAsync(title, edit with { Warnings = notes }))
            {
                Summary = "The replacement was not applied. The results are as they were.";
                return;
            }
            // The listed places have moved or gone: the list would only mislead.
            Results.Clear();
            _searched = null;
            Total = 0;
            Summary = $"Replaced {Count(result.Replaced, "match", "matches")} in {Count(files, "file", "files")}. The changed files are open and unsaved; Find again to see what is left."
                + (edit.Warnings.Count == 0 ? "" : " " + string.Join(" ", edit.Warnings));
            _host.ShowStatus($"Structural replace changed {Count(files, "file", "files")}.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A file changed after the edit was computed, or the worker refused: nothing was applied.
            Summary = "Nothing was replaced: " + exception.Message;
        }
        finally
        {
            IsReplacing = false;
        }
    }

    private static bool SamePlaceholders(IReadOnlyList<StructuralSearchPlaceholder>? left, IReadOnlyList<StructuralSearchPlaceholder> right) =>
        (left ?? []).OrderBy(item => item.Name, StringComparer.Ordinal).SequenceEqual(right.OrderBy(item => item.Name, StringComparer.Ordinal));

    // ------------------------------------------------------------------ saved searches

    public ObservableCollection<StructuralSearchSavedSearch> SavedSearches { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveSearchCommand))]
    public partial string SaveName { get; set; } = "";

    [ObservableProperty]
    public partial StructuralSearchSavedSearch? SelectedSaved { get; set; }

    partial void OnSelectedSavedChanged(StructuralSearchSavedSearch? value)
    {
        if (value is null) return;
        Apply(value.Pattern, value.Replacement, value.Placeholders);
        Scope = Scopes.FirstOrDefault(choice => choice.Scope == value.Scope) ?? Scope;
        SaveName = value.Name;
    }

    private bool CanSaveSearch() => SaveName.Trim().Length != 0;

    [RelayCommand(CanExecute = nameof(CanSaveSearch))]
    private async Task SaveSearchAsync()
    {
        if (_host.Workspace?.Path is not { } workspace)
        {
            _host.ShowStatus("Open a solution to keep searches for it.");
            return;
        }
        if (string.IsNullOrWhiteSpace(Pattern))
        {
            Summary = "Write a pattern to save.";
            return;
        }
        var name = SaveName.Trim();
        int existing = SavedSearches.ToList().FindIndex(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing < 0 && SavedSearches.Count >= SavedLimit)
        {
            Summary = $"{SavedLimit} searches are kept at most. Delete one to save another.";
            return;
        }
        var saved = new StructuralSearchSavedSearch(name, Pattern, Replacement.Length == 0 ? null : Replacement, Scope.Scope, PlaceholderSettings());
        if (existing >= 0) SavedSearches[existing] = saved;
        else SavedSearches.Add(saved);
        await PersistAsync(workspace);
        Summary = $"Saved “{name}”.";
    }

    [RelayCommand]
    private async Task DeleteSavedAsync(StructuralSearchSavedSearch? saved)
    {
        saved ??= SelectedSaved;
        if (saved is null || _host.Workspace?.Path is not { } workspace) return;
        SavedSearches.Remove(saved);
        if (SelectedSaved == saved) SelectedSaved = null;
        await PersistAsync(workspace);
        Summary = $"Deleted “{saved.Name}”.";
    }

    private async Task LoadSavedAsync(string workspace)
    {
        var items = await _host.LoadSearchesAsync(workspace, _host.Lifetime);
        SavedSearches.Clear();
        foreach (var item in items.Where(item => item.Name.Length != 0).Take(SavedLimit)) SavedSearches.Add(item);
        // The last search comes back as it was, unless something was typed before the file was read.
        if (Pattern.Length == 0 && items.FirstOrDefault(item => item.Name.Length == 0) is { } last)
        {
            Apply(last.Pattern, last.Replacement, last.Placeholders);
            Scope = Scopes.FirstOrDefault(choice => choice.Scope == last.Scope) ?? Scope;
        }
    }

    private Task SaveLastAsync(string workspace) => PersistAsync(workspace);

    private async Task PersistAsync(string workspace)
    {
        var last = new StructuralSearchSavedSearch("", Pattern, Replacement.Length == 0 ? null : Replacement, Scope.Scope, PlaceholderSettings());
        try
        {
            await _host.SaveSearchesAsync(workspace, [last, .. SavedSearches], _host.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _host.ShowStatus("Structural searches could not be saved: " + exception.Message);
        }
    }
}

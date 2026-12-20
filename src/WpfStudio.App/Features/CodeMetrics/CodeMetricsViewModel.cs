using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.CodeMetrics;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.CodeMetrics;

/// <summary>What Code metrics needs from the shell.</summary>
public interface ICodeMetricHost
{
    WorkspaceSnapshot? Workspace { get; }
    /// <summary>The path of the C# file in the editor, or null.</summary>
    string? ActiveCSharpFile { get; }
    CancellationToken Lifetime { get; }
    /// <summary>Sends unsaved editor text to the language worker, so what is measured is what is on screen.</summary>
    Task SyncEditorsAsync(CancellationToken token);
    Task<CodeMetricsResult> GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken token);
    Task<CodeMetricHistoryRead> ReadChangeHistoryAsync(string workspacePath, DateTimeOffset? since, CancellationToken token);
    Task NavigateAsync(string path, int line, int column);
    bool CopyText(string text);
    Task<string?> PickCsvPathAsync(string suggestedFileName);
    Task<CodeMetricThresholds?> LoadThresholdsAsync(string workspacePath, CancellationToken token);
    /// <summary>Remembers the thresholds for the workspace; the host writes them in the background.</summary>
    void SaveThresholds(string workspacePath, CodeMetricThresholds thresholds);
    void ReportStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void OverlayChanged(bool open);
    DateTimeOffset Now { get; }
    TimeZoneInfo TimeZone { get; }
}

/// <summary>
/// Code > Code metrics…: Visual Studio's code metrics for the solution, a project or the file in the editor, in a virtualised
/// tree-table, and a Hotspots tab that ranks members and types by complexity times how often their file changed in Git.
/// Nothing is calculated until the user presses Calculate, and the change history is read only while the Hotspots tab is open.
/// </summary>
public sealed partial class CodeMetricsViewModel(ICodeMetricHost host) : ObservableObject
{
    private List<CodeMetricRow> _roots = [];
    private long _generation;
    private bool _loadingThresholds;
    private CancellationTokenSource? _history;
    /// <summary>The period and the calculation the shown hotspots were ranked for; a change to either ranks again.</summary>
    private (CodeMetricPeriod Period, long Generation, CodeMetricLevel Level)? _rankedFor;
    private CodeMetricHistoryRead? _read;
    private (CodeMetricPeriod Period, string Workspace)? _readFor;

    // ------------------------------------------------------------------ Opening and closing

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => host.OverlayChanged(value);

    /// <summary>The second tab; false for the metrics table.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyAsTextCommand), nameof(SaveCsvCommand))]
    public partial bool IsHotspotsTab { get; set; }

    partial void OnIsHotspotsTabChanged(bool value)
    {
        if (value) RankHotspots();
    }

    public BulkObservableCollection<CodeMetricScope> Scopes { get; } = [new("Whole solution", null)];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CalculateCommand))]
    public partial CodeMetricScope? Scope { get; set; }

    /// <summary>The path of the workspace the results and thresholds belong to.</summary>
    public string? WorkspacePath { get; private set; }

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (host.Workspace is not { } workspace)
        {
            host.ReportStatus("Open a solution or project to calculate its code metrics.");
            return;
        }
        if (!string.Equals(WorkspacePath, workspace.Path, StringComparison.OrdinalIgnoreCase)) Clear();
        WorkspacePath = workspace.Path;
        var selected = Scope;
        var projects = CSharpProjects(workspace);
        var file = host.ActiveCSharpFile;
        var owner = file is null ? null : projects.FirstOrDefault(project => project.Files.Any(item => !item.IsGenerated && string.Equals(item.Path, file, StringComparison.OrdinalIgnoreCase)));
        Scopes.ReplaceAll([new("Whole solution", null), .. projects.Select(project => new CodeMetricScope(project.Name, project.ProjectPath)),
            .. owner is null ? [] : new[] { new CodeMetricScope("This file: " + Path.GetFileName(file), owner.ProjectPath, file) }]);
        Scope = Scopes.FirstOrDefault(scope => selected is not null && string.Equals(scope.ProjectPath, selected.ProjectPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(scope.FilePath, selected.FilePath, StringComparison.OrdinalIgnoreCase)) ?? Scopes[0];
        IsOpen = true;
        _loadingThresholds = true;
        try
        {
            var saved = (await host.LoadThresholdsAsync(workspace.Path, host.Lifetime))?.Clamped() ?? new();
            ComplexityThreshold = saved.Complexity;
            MaintainabilityThreshold = saved.Maintainability;
        }
        finally
        {
            _loadingThresholds = false;
        }
        ApplyThresholds();
    }

    [RelayCommand]
    private void Close()
    {
        if (IsCalculating) CalculateCancelCommand.Execute(null);
        _history?.Cancel();
        IsOpen = false;
    }

    /// <summary>A workspace opened or closed: results that belong to another one are dropped.</summary>
    public void WorkspaceChanged(WorkspaceSnapshot? workspace)
    {
        if (workspace is not null && string.Equals(workspace.Path, WorkspacePath, StringComparison.OrdinalIgnoreCase)) return;
        if (IsCalculating) CalculateCancelCommand.Execute(null);
        Clear();
        WorkspacePath = null;
        if (IsOpen) IsOpen = false;
    }

    private void Clear()
    {
        _generation++;
        _history?.Cancel();
        _roots = [];
        Rows.ReplaceAll([]);
        Hotspots.ReplaceAll([]);
        _rankedFor = null;
        _read = null;
        _readFor = null;
        HasResults = false;
        Status = "";
        HotspotsMessage = null;
    }

    private static List<WorkspaceProject> CSharpProjects(WorkspaceSnapshot workspace) => [.. workspace.Projects
        .Where(project => project.ProjectPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        .DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)];

    // ------------------------------------------------------------------ Calculating

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyAsTextCommand), nameof(SaveCsvCommand))]
    public partial bool IsCalculating { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyAsTextCommand), nameof(SaveCsvCommand))]
    public partial bool HasResults { get; set; }

    private bool CanCalculate() => Scope is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCalculate))]
    private async Task CalculateAsync(CancellationToken token)
    {
        if (host.Workspace is not { } workspace || Scope is not { } scope) return;
        var targets = scope.ProjectPath is { } only ? CSharpProjects(workspace).Where(project => string.Equals(project.ProjectPath, only, StringComparison.OrdinalIgnoreCase)).ToList()
            : CSharpProjects(workspace);
        if (targets.Count == 0)
        {
            Status = "The workspace has no C# project to measure.";
            return;
        }
        long generation = ++_generation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, host.Lifetime);
        IsCalculating = true;
        Progress = 0;
        Status = "Sending open files to the language worker…";
        var roots = new List<CodeMetricNode>();
        var problems = new List<string>();
        int files = 0, skipped = 0, done = 0;
        try
        {
            await host.SyncEditorsAsync(linked.Token);
            foreach (var project in targets)
            {
                Status = $"Measuring {project.Name} ({done + 1} of {targets.Count})…";
                var result = await host.GetCodeMetricsAsync(new(generation, project.ProjectPath, scope.FilePath), linked.Token);
                if (generation != _generation || result.Generation != generation) return;
                if (result.Accepted)
                {
                    roots.Add(CodeMetricTree.Build(result));
                    files += result.FilesMeasured;
                    skipped += result.GeneratedFilesSkipped;
                }
                else problems.Add($"{project.Name}: {result.Status}");
                Progress = (double)++done / targets.Count;
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            problems.Insert(0, done == 0 ? "Stopped before any project was measured." : $"Stopped after {done} of {targets.Count} projects.");
        }
        finally
        {
            IsCalculating = false;
        }
        if (generation != _generation) return;
        _read = null;
        Show(roots);
        var summary = roots.Count == 0 ? "Nothing was measured."
            : $"{Count(roots.Sum(root => root.DescendantsAndSelf().Count(node => node.Level == CodeMetricLevel.Type)), "type")} in {Count(files, "file")}"
              + (skipped > 0 ? $"; {Count(skipped, "generated file")} left out." : ".");
        Status = string.Join(" ", [summary, .. problems]);
        host.ReportStatus("Code metrics: " + summary);
        _rankedFor = null;
        if (IsHotspotsTab) RankHotspots();
    }

    private void Show(List<CodeMetricNode> roots)
    {
        _roots = [.. roots.Select(root => new CodeMetricRow(root, null, ExpandedChanged))];
        HasResults = _roots.Count > 0;
        ApplyThresholds();
    }

    private static string Count(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

    // ------------------------------------------------------------------ The table: search, attention, sorting, opening

    /// <summary>The rows shown, in order: the virtualised table's items.</summary>
    public BulkObservableCollection<CodeMetricRow> Rows { get; } = [];

    [ObservableProperty]
    public partial CodeMetricRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Refresh();

    [ObservableProperty]
    public partial bool AttentionOnly { get; set; }

    partial void OnAttentionOnlyChanged(bool value) => Refresh();

    [ObservableProperty]
    public partial int ComplexityThreshold { get; set; } = CodeMetricThresholds.DefaultComplexity;

    partial void OnComplexityThresholdChanged(int value) => ThresholdChanged();

    [ObservableProperty]
    public partial int MaintainabilityThreshold { get; set; } = CodeMetricThresholds.DefaultMaintainability;

    partial void OnMaintainabilityThresholdChanged(int value) => ThresholdChanged();

    [ObservableProperty]
    public partial int AttentionCount { get; set; }

    [ObservableProperty]
    public partial CodeMetricColumn? SortColumn { get; set; }

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    /// <summary>Said in the table's place when rows exist but the filters hide them all.</summary>
    public bool NothingMatches => HasResults && Rows.Count == 0;

    public CodeMetricThresholds Thresholds => new CodeMetricThresholds(ComplexityThreshold, MaintainabilityThreshold).Clamped();

    private void ThresholdChanged()
    {
        if (_loadingThresholds) return;
        if (WorkspacePath is { } workspace) host.SaveThresholds(workspace, Thresholds);
        ApplyThresholds();
    }

    private void ApplyThresholds()
    {
        var thresholds = Thresholds;
        int marked = 0;
        foreach (var row in _roots.SelectMany(Descendants))
        {
            row.AttentionReason = thresholds.Reason(row.Node);
            if (row.AttentionReason is not null) marked++;
        }
        AttentionCount = marked;
        Refresh();
    }

    /// <summary>Clicking a column header: a new column sorts its numbers largest first, the same column again reverses.</summary>
    [RelayCommand]
    private void Sort(CodeMetricColumn column)
    {
        SortDescending = SortColumn == column ? !SortDescending : column != CodeMetricColumn.Name;
        SortColumn = column;
        Refresh();
    }

    [RelayCommand]
    private void ExpandAll() => SetExpanded(true);

    [RelayCommand]
    private void CollapseAll() => SetExpanded(false);

    private void SetExpanded(bool expanded)
    {
        _refreshing = true;
        try
        {
            foreach (var row in _roots.SelectMany(Descendants).Where(row => row.HasChildren)) row.IsExpanded = expanded || row.Node.Level == CodeMetricLevel.Project;
        }
        finally
        {
            _refreshing = false;
        }
        Refresh();
    }

    private bool _refreshing;
    /// <summary>The rows the filters let through, listed or inside a closed row.</summary>
    private HashSet<CodeMetricRow> _shown = [];

    /// <summary>
    /// Lists the rows to show. With a filter on, a row is shown when it matches, sits under a row whose name matches, or has a
    /// matching row below it; rows of that last kind are listed open. Siblings are sorted by the chosen column.
    /// </summary>
    private void Refresh()
    {
        if (_refreshing) return;
        var search = Search.Trim();
        bool filtering = search.Length > 0 || AttentionOnly;
        var thresholds = Thresholds;
        var shown = new HashSet<CodeMetricRow>();
        _refreshing = true;
        try
        {
            foreach (var root in _roots) Mark(root, false);
        }
        finally
        {
            _refreshing = false;
        }
        _shown = shown;
        var rows = new List<CodeMetricRow>();
        foreach (var root in Sorted(_roots)) Emit(root, rows);
        var selected = SelectedRow;
        Rows.ReplaceAll(rows);
        SelectedRow = selected is not null && shown.Contains(selected) && rows.Contains(selected) ? selected : null;
        OnPropertyChanged(nameof(NothingMatches));

        bool Mark(CodeMetricRow row, bool underMatch)
        {
            bool named = search.Length > 0 && row.Name.Contains(search, StringComparison.OrdinalIgnoreCase);
            bool self = (search.Length == 0 || underMatch || named) && (!AttentionOnly || thresholds.NeedsAttention(row.Node));
            bool below = false;
            foreach (var child in row.Children) below |= Mark(child, underMatch || named);
            row.IsOpenedByFilter = filtering && below;
            if (self || below) shown.Add(row);
            return self || below;
        }
    }

    private void Emit(CodeMetricRow row, List<CodeMetricRow> rows)
    {
        if (!_shown.Contains(row)) return;
        rows.Add(row);
        if (row.ShowsChildren) foreach (var child in Sorted(row.Children)) Emit(child, rows);
    }

    /// <summary>One row opened or closed: only the rows under it change, so the table keeps its place and its selection.</summary>
    private void ExpandedChanged(CodeMetricRow row)
    {
        if (_refreshing) return;
        int index = Rows.IndexOf(row);
        if (index < 0) return;
        int end = index + 1;
        while (end < Rows.Count && Rows[end].Node.Level > row.Node.Level) end++;
        for (int at = end - 1; at > index; at--) Rows.RemoveAt(at);
        if (!row.ShowsChildren)
        {
            if (SelectedRow is { } selected && !Rows.Contains(selected)) SelectedRow = row;
            return;
        }
        var under = new List<CodeMetricRow>();
        foreach (var child in Sorted(row.Children)) Emit(child, under);
        for (int offset = 0; offset < under.Count; offset++) Rows.Insert(index + 1 + offset, under[offset]);
    }

    private IEnumerable<CodeMetricRow> Sorted(IEnumerable<CodeMetricRow> rows)
    {
        if (SortColumn is not { } column) return rows;
        Func<CodeMetricRow, int> key = column switch
        {
            CodeMetricColumn.Maintainability => row => row.MaintainabilityIndex,
            CodeMetricColumn.Complexity => row => row.CyclomaticComplexity,
            CodeMetricColumn.Depth => row => row.Node.DepthOfInheritance ?? -1,
            CodeMetricColumn.Coupling => row => row.ClassCoupling,
            CodeMetricColumn.SourceLines => row => row.SourceLines,
            CodeMetricColumn.ExecutableLines => row => row.ExecutableLines,
            _ => _ => 0
        };
        var ordered = column == CodeMetricColumn.Name
            ? (SortDescending ? rows.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase) : rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase))
            : SortDescending ? rows.OrderByDescending(key) : rows.OrderBy(key);
        return ordered.ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<CodeMetricRow> Descendants(CodeMetricRow row) => [row, .. row.Children.SelectMany(Descendants)];

    /// <summary>Double-click or Enter: the declaration of a type or member; a project or namespace opens or closes instead.</summary>
    [RelayCommand]
    private async Task OpenRowAsync(object? item)
    {
        var node = item switch { CodeMetricRow row => row.Node, CodeMetricHotspotRow hotspot => hotspot.Node, _ => null };
        if (node is null) return;
        if (!node.HasDeclaration)
        {
            if (item is CodeMetricRow { HasChildren: true } parent) parent.ShowsChildren = !parent.ShowsChildren;
            return;
        }
        IsOpen = false;
        await host.NavigateAsync(node.Path!, node.Line, node.Column);
    }

    // ------------------------------------------------------------------ Copy and save

    private bool CanExport() => !IsCalculating && (IsHotspotsTab ? Hotspots.Count > 0 : HasResults);

    /// <summary>The rows the filters let through, in the table's order, including those inside closed rows.</summary>
    private List<CodeMetricNode> FilteredNodes()
    {
        var search = Search.Trim();
        var thresholds = Thresholds;
        var nodes = new List<CodeMetricNode>();
        foreach (var root in Sorted(_roots)) Walk(root, false);
        return nodes;

        bool Walk(CodeMetricRow row, bool underMatch)
        {
            bool named = search.Length > 0 && row.Name.Contains(search, StringComparison.OrdinalIgnoreCase);
            bool self = (search.Length == 0 || underMatch || named) && (!AttentionOnly || thresholds.NeedsAttention(row.Node));
            int at = nodes.Count;
            bool below = false;
            foreach (var child in Sorted(row.Children)) below |= Walk(child, underMatch || named);
            if (self || below) nodes.Insert(at, row.Node);
            return self || below;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void CopyAsText()
    {
        var text = IsHotspotsTab ? CodeMetricExport.HotspotsText(Hotspots.Select(row => row.Hotspot), host.TimeZone) : CodeMetricExport.MetricsText(FilteredNodes());
        host.ReportStatus(host.CopyText(text) ? (IsHotspotsTab ? "Hotspots copied as text" : "Code metrics copied as text") : "Another application is using the clipboard. Try again.");
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task SaveCsvAsync()
    {
        var name = Path.GetFileNameWithoutExtension(WorkspacePath) is { Length: > 0 } workspace ? workspace : "Solution";
        var path = await host.PickCsvPathAsync($"{name} {(IsHotspotsTab ? "hotspots" : "code metrics")}.csv");
        if (path is null) return;
        var csv = IsHotspotsTab ? CodeMetricExport.HotspotsCsv(Hotspots.Select(row => row.Hotspot), host.TimeZone) : CodeMetricExport.MetricsCsv(FilteredNodes());
        try
        {
            // With a byte order mark, so Excel reads names outside ASCII correctly.
            await AtomicFile.WriteAsync(path, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv)], host.Lifetime);
            host.ReportStatus("Saved " + Path.GetFileName(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            host.ReportStatus("The CSV file could not be saved: " + exception.Message);
        }
    }

    // ------------------------------------------------------------------ Hotspots

    private static readonly CodeMetricPeriodChoice[] PeriodChoices = [new(CodeMetricPeriod.ThreeMonths, "Last 3 months"), new(CodeMetricPeriod.SixMonths, "Last 6 months"),
        new(CodeMetricPeriod.TwelveMonths, "Last 12 months"), new(CodeMetricPeriod.AllTime, "All time")];

    public IReadOnlyList<CodeMetricPeriodChoice> Periods => PeriodChoices;

    /// <summary>Twelve months unless the user picks another period.</summary>
    [ObservableProperty]
    public partial CodeMetricPeriodChoice? Period { get; set; } = PeriodChoices[2];

    partial void OnPeriodChanged(CodeMetricPeriodChoice? value)
    {
        if (IsHotspotsTab) RankHotspots();
    }

    /// <summary>Rank types rather than members.</summary>
    [ObservableProperty]
    public partial bool RankTypes { get; set; }

    partial void OnRankTypesChanged(bool value)
    {
        if (IsHotspotsTab) RankHotspots();
    }

    public BulkObservableCollection<CodeMetricHotspotRow> Hotspots { get; } = [];

    [ObservableProperty]
    public partial CodeMetricHotspotRow? SelectedHotspot { get; set; }

    [ObservableProperty]
    public partial bool IsReadingHistory { get; set; }

    /// <summary>Said in the list's place: calculate first, not a Git repository, nothing changed, or what went wrong.</summary>
    [ObservableProperty]
    public partial string? HotspotsMessage { get; set; }

    [ObservableProperty]
    public partial string HotspotsSummary { get; set; } = "";

    private void RankHotspots() => RankHotspotsAsync().Forget(exception => HotspotsMessage = "The change history could not be read: " + exception.Message);

    private async Task RankHotspotsAsync()
    {
        var period = Period?.Period ?? CodeMetricPeriod.TwelveMonths;
        var level = RankTypes ? CodeMetricLevel.Type : CodeMetricLevel.Member;
        if (!HasResults || WorkspacePath is not { } workspace)
        {
            Hotspots.ReplaceAll([]);
            HotspotsMessage = "Calculate the code metrics first: hotspots are the complex code whose files change most.";
            CopyAsTextCommand.NotifyCanExecuteChanged();
            SaveCsvCommand.NotifyCanExecuteChanged();
            return;
        }
        // A read for another period still under way is stopped first, so its answer can never fill the table under this period.
        _history?.Cancel();
        if (_rankedFor == (period, _generation, level)) return;
        using var cancel = _history = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        long generation = _generation;
        try
        {
            if (_read is null || _readFor != (period, workspace))
            {
                IsReadingHistory = true;
                HotspotsMessage = null;
                Hotspots.ReplaceAll([]);
                // The table is empty now: whatever comes next ranks again, from a read kept for its period when there is one.
                _rankedFor = null;
                var read = await host.ReadChangeHistoryAsync(workspace, CodeMetricGitLog.Since(period, host.Now), cancel.Token);
                if (cancel.IsCancellationRequested) return;
                _read = read;
                _readFor = (period, workspace);
            }
            if (generation != _generation) return;
            _rankedFor = (period, generation, level);
            if (_read.History is not { } history || _read.RepositoryRoot is not { } root)
            {
                Hotspots.ReplaceAll([]);
                HotspotsMessage = _read.Message ?? "There is no change history to rank by.";
                HotspotsSummary = "";
                return;
            }
            var ranked = CodeMetricHotspots.Rank(_roots.Select(row => row.Node), level, history, root);
            Hotspots.ReplaceAll(ranked.Select(hotspot => new CodeMetricHotspotRow(hotspot, host.TimeZone)));
            HotspotsMessage = ranked.Count == 0 ? $"None of the measured {(RankTypes ? "types" : "members")} has both complexity and changes in this period." : null;
            HotspotsSummary = $"{Count(history.Commits, "commit")} read" + (ranked.Count == CodeMetricHotspots.Limit ? $"; the top {CodeMetricHotspots.Limit:N0} are listed." : ".");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_history, cancel))
            {
                _history = null;
                IsReadingHistory = false;
            }
            CopyAsTextCommand.NotifyCanExecuteChanged();
            SaveCsvCommand.NotifyCanExecuteChanged();
        }
    }
}

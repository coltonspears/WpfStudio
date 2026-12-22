using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.App.Features.Benchmarks;

/// <summary>What the benchmarks window needs from the shell. Every member is called on the UI thread.</summary>
public interface IBenchmarkHost
{
    /// <summary>The open solution or folder; null when none is open.</summary>
    string? WorkspacePath { get; }
    CancellationToken Lifetime { get; }
    /// <summary>The IDE is debugging a program, which competes with the benchmarks for the machine.</summary>
    bool IsDebugging { get; }
    /// <summary>The solution's benchmarks as the language worker finds them, after the editors' text reached it.</summary>
    Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Saves the open documents and runs the request under the workspace's operation gate, its output in the Output pane, handing each
    /// line to <paramref name="line"/> as well (on a pool thread). Null when nothing ran: another operation holds the workspace, or saving
    /// was cancelled; the status bar says which.
    /// </summary>
    Task<BenchmarkRunOutcome?> RunAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken);
    Task<bool> ConfirmAsync(string title, string message);
    Task OpenAsync(string path, int line, int column);
    /// <summary>A save-file dialog; null when the user cancels.</summary>
    Task<string?> PickSavePathAsync(string title, string filter, string suggestedFileName);
    /// <summary>False when the clipboard could not be written.</summary>
    bool CopyText(string text);
    void ShowOutput();
    /// <summary>The window opened or closed, so the designer's native preview can step aside.</summary>
    void OverlayChanged(bool open);
    void ReportStatus(string status);
}

/// <summary>A run that started: its id, known at once, and what it ends with. The task does not fault.</summary>
public sealed record BenchmarkRunStart(string RunId, Task<BenchmarkRunRecord> Completion);

/// <summary>
/// Tools › Benchmarks…: the solution's BenchmarkDotNet benchmarks as a tree of projects, classes and methods, each with a Run button;
/// the job, the memory diagnoser and the regression threshold from dropdowns; then a run's results against the previous run or the
/// pinned baseline, with a chart of one benchmark's mean across the history. Nothing is typed: every value comes from a list.
/// One run goes at a time, and it goes on when the window closes.
/// </summary>
public sealed partial class BenchmarksViewModel : ObservableObject
{
    private readonly IBenchmarkHost _host;
    private readonly BenchmarkHistory _history;
    private BenchmarkCatalog _catalog = new([], []);
    private IReadOnlyList<BenchmarkRunRecord> _runs = [];
    private BenchmarkComparison? _comparison;
    private string? _historyFor;
    private string? _catalogFor;
    private CancellationTokenSource? _stop;

    public BenchmarksViewModel(IBenchmarkHost host, string dataDirectory)
    {
        _host = host;
        _history = new BenchmarkHistory(dataDirectory);
        SelectedJob = Jobs[1];
        SelectedThreshold = Thresholds[1];
        SelectedCompare = CompareModes[0];
    }

    // ------------------------------------------------------------------ The choices

    public IReadOnlyList<BenchmarkChoice<BenchmarkJob>> Jobs { get; } =
    [
        new("Dry", BenchmarkJob.Dry, "Runs each benchmark once, to check that it runs at all. The numbers mean nothing."),
        new("Short", BenchmarkJob.Short, "A few iterations: rough numbers in seconds per benchmark."),
        new("Medium", BenchmarkJob.Medium, "More iterations: steadier numbers, a minute or so per benchmark."),
        new("Default", BenchmarkJob.Default, "As many iterations as BenchmarkDotNet needs: the most precise, and minutes per benchmark."),
    ];

    [ObservableProperty]
    public partial BenchmarkChoice<BenchmarkJob> SelectedJob { get; set; }

    /// <summary>Measure allocations with --memory. A class with [MemoryDiagnoser] has them either way.</summary>
    [ObservableProperty]
    public partial bool Memory { get; set; } = true;

    public IReadOnlyList<BenchmarkChoice<double>> Thresholds { get; } = [.. BenchmarkComparer.Thresholds.Select(value => new BenchmarkChoice<double>(BenchmarkFormat.Percent(value).TrimStart('+'), value))];

    [ObservableProperty]
    public partial BenchmarkChoice<double> SelectedThreshold { get; set; }

    partial void OnSelectedThresholdChanged(BenchmarkChoice<double> value) => RefreshResults();

    public IReadOnlyList<BenchmarkChoice<BenchmarkCompareMode>> CompareModes { get; } =
    [
        new("Previous run", BenchmarkCompareMode.Previous, "The latest earlier run of the same project that measured these benchmarks"),
        new("Pinned baseline", BenchmarkCompareMode.Baseline, "The run you pinned for this project"),
    ];

    [ObservableProperty]
    public partial BenchmarkChoice<BenchmarkCompareMode> SelectedCompare { get; set; }

    partial void OnSelectedCompareChanged(BenchmarkChoice<BenchmarkCompareMode> value) => RefreshResults();

    // ------------------------------------------------------------------ The window

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.OverlayChanged(value);

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>What went wrong: reading the benchmarks, the history, or saving an export.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunNodeCommand), nameof(CancelCommand), nameof(RefreshCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>The id of the run going on; null when none is.</summary>
    public string? RunningId { get; private set; }
    public string? RunningProject { get; private set; }
    public DateTimeOffset? RunningSince { get; private set; }

    private string? SolutionDirectory => _host.WorkspacePath is { Length: > 0 } path ? Directory.Exists(path) ? path : Path.GetDirectoryName(path) : null;

    /// <summary>Opens the window and reads the benchmarks and the history anew.</summary>
    public async Task OpenAsync()
    {
        IsOpen = true;
        await LoadAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadAsync();

    private bool CanRefresh() => !IsLoading;

    /// <summary>The open solution changed: what was read is of the old one.</summary>
    public void WorkspaceChanged()
    {
        _catalog = new([], []);
        _catalogFor = null;
        _historyFor = null;
        _runs = [];
        Projects.Clear();
        Runs.Clear();
        SelectedRun = null;
        RefreshResults();
        CatalogStatus = null;
        NotifyTree();
        // LoadAsync puts what goes wrong into Error itself.
        if (IsOpen) LoadAsync().Forget();
    }

    private async Task LoadAsync()
    {
        Error = null;
        if (_host.WorkspacePath is null)
        {
            NotifyTree();
            return;
        }
        IsLoading = true;
        try
        {
            await CatalogAsync(_host.Lifetime);
            await EnsureHistoryAsync();
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Error = "The benchmarks could not be read: " + exception.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ------------------------------------------------------------------ The tree

    public ObservableCollection<BenchmarkNode> Projects { get; } = [];
    public bool HasBenchmarks => Projects.Count > 0;

    /// <summary>Why the tree is empty or partial, as the language worker says it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText), nameof(CatalogNote))]
    public partial string? CatalogStatus { get; set; }

    /// <summary>What the tree's place says while it has no project.</summary>
    public string? EmptyText => HasBenchmarks ? null
        : IsLoading ? "Finding the benchmarks…"
        : _host.WorkspacePath is null ? "Open a solution to find its benchmarks."
        : _catalogFor is null ? CatalogStatus
        : (CatalogStatus ?? "No project of this solution references BenchmarkDotNet.")
          + " Add the BenchmarkDotNet package to a console project, mark public methods with [Benchmark], and pass Main's arguments on with BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).";

    /// <summary>What the language worker says about a tree that has projects, such as a list cut short.</summary>
    public string? CatalogNote => HasBenchmarks ? CatalogStatus : null;

    [ObservableProperty]
    public partial BenchmarkNode? SelectedNode { get; set; }

    /// <summary>Reads the benchmarks from the language worker and shows them; the agents' tools read them through here too.</summary>
    public async Task<BenchmarkCatalog> CatalogAsync(CancellationToken cancellationToken)
    {
        var workspace = _host.WorkspacePath;
        var catalog = await _host.GetBenchmarksAsync(cancellationToken);
        if (workspace != _host.WorkspacePath) return catalog;
        _catalog = catalog;
        _catalogFor = workspace;
        ShowCatalog();
        return catalog;
    }

    private void ShowCatalog()
    {
        // The rows that were open stay open.
        var expanded = Projects.SelectMany(project => project.Children.Prepend(project)).Where(node => node.IsExpanded).Select(Identity).ToHashSet(StringComparer.Ordinal);
        bool first = Projects.Count == 0;
        Projects.Clear();
        foreach (var project in _catalog.Projects)
        {
            var classes = BenchmarkCatalogQuery.ClassesOf(_catalog, project.ProjectPath);
            int methods = classes.Sum(entry => entry.Methods.Count);
            var node = new BenchmarkNode(BenchmarkNodeKind.Project, project.Name, project.ProjectPath, project.Restored && methods > 0 ? [BenchmarkFilter.Everything] : [])
            {
                Detail = !project.Restored ? "not restored" : methods == 1 ? "1 benchmark" : $"{methods} benchmarks",
                Problem = project.Restored ? null : "Its packages are not restored, so its benchmarks cannot be read yet. Build or restore it, then refresh.",
                ToolTip = project.ProjectPath,
            };
            foreach (var entry in classes)
            {
                var type = new BenchmarkNode(BenchmarkNodeKind.Class, ShortName(entry), project.ProjectPath, BenchmarkCatalogQuery.ClassFilters(_catalog, entry))
                {
                    Detail = ClassDetail(entry),
                    Problem = entry.Problem,
                    ToolTip = BenchmarkCatalogQuery.DisplayName(entry) + (entry.Problem is { } problem ? Environment.NewLine + problem : ""),
                    Path = entry.Path, Line = entry.Line, Column = entry.Column,
                };
                foreach (var method in entry.Methods)
                    type.Children.Add(new BenchmarkNode(BenchmarkNodeKind.Method, method.Name, project.ProjectPath, [BenchmarkCatalogQuery.MethodFilter(entry, method)])
                    {
                        Detail = MethodDetail(method),
                        IsBaseline = method.IsBaseline,
                        ToolTip = BenchmarkCatalogQuery.MethodFilter(entry, method) + (method.Description is { } description ? Environment.NewLine + description : "")
                            + (method.IsBaseline ? Environment.NewLine + "The baseline: the Ratio column divides by its mean." : ""),
                        Path = method.Path, Line = method.Line, Column = method.Column,
                    });
                type.IsExpanded = expanded.Contains(Identity(type));
                node.Children.Add(type);
            }
            node.IsExpanded = first || expanded.Contains(Identity(node));
            Projects.Add(node);
        }
        CatalogStatus = _catalog.Status;
        NotifyTree();

        static string Identity(BenchmarkNode node) => node.ProjectPath + "|" + node.Kind + "|" + node.Name;
    }

    private void NotifyTree()
    {
        OnPropertyChanged(nameof(HasBenchmarks));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(CatalogNote));
    }

    private static string ShortName(BenchmarkClassEntry entry)
    {
        var name = BenchmarkCatalogQuery.DisplayName(entry);
        var space = entry.TypeFilter.Length > 0 && name.Length > 0 ? CommonNamespaceLength(entry) : 0;
        return space > 0 ? name[space..] : name;
    }

    /// <summary>The length of the namespace and its dot at the start of the display name: what the type filter has before the outer types.</summary>
    private static int CommonNamespaceLength(BenchmarkClassEntry entry)
    {
        var name = entry.ClassName;
        var plus = name.IndexOf('+', StringComparison.Ordinal);
        var outermost = plus < 0 ? name : name[..plus];
        var dot = outermost.LastIndexOf('.');
        return dot < 0 ? 0 : dot + 1;
    }

    private static string? ClassDetail(BenchmarkClassEntry entry)
    {
        var parts = new List<string>();
        if (entry.Parameters is { Count: > 0 } parameters)
            parts.Add(string.Join(", ", parameters.Select(parameter => parameter.Values.Count > 0 ? $"{parameter.Name} = {string.Join(" | ", parameter.Values)}" : $"{parameter.Name} from {parameter.Source}")));
        if (entry.MemoryDiagnoser) parts.Add("memory");
        if (entry.Categories is { Count: > 0 } categories) parts.Add(string.Join(", ", categories));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string? MethodDetail(BenchmarkMethodEntry method)
    {
        var parts = new List<string>();
        if (method.IsBaseline) parts.Add("baseline");
        if (method.Arguments is { Count: > 0 } arguments)
            parts.Add($"({string.Join(", ", arguments)}) " + (method.ArgumentSets > 0 ? $"× {method.ArgumentSets}" : method.ArgumentsSource is { } source ? "from " + source : ""));
        if (method.Categories is { Count: > 0 } categories) parts.Add(string.Join(", ", categories));
        return parts.Count == 0 ? null : string.Join(" · ", parts).TrimEnd();
    }

    /// <summary>Opens a class or method in the editor; the window steps aside so that it can be seen.</summary>
    [RelayCommand]
    private Task OpenNodeAsync(BenchmarkNode? node)
    {
        if (node?.Path is not { } path) return Task.CompletedTask;
        IsOpen = false;
        return _host.OpenAsync(path, node.Line, node.Column);
    }

    // ------------------------------------------------------------------ Running

    [RelayCommand(CanExecute = nameof(CanRunNode))]
    private Task RunNodeAsync(BenchmarkNode? node) => node is { CanRun: true } ? RunAsync(node.ProjectPath, node.Filters) : Task.CompletedTask;

    private bool CanRunNode(BenchmarkNode? node) => !IsRunning && node is { CanRun: true };

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel()
    {
        // The status first: cancelling can end the run at once, here or on another thread, and its outcome must come after this.
        Status = "Cancelling…";
        _stop?.Cancel();
    }

    /// <summary>
    /// Runs the benchmark method around the line, or every benchmark of the class around it, as "Run benchmark at caret" does.
    /// False when the line is in no benchmark.
    /// </summary>
    public async Task<bool> RunAtAsync(string path, int line)
    {
        if (IsRunning)
        {
            _host.ReportStatus("Benchmarks are already running");
            return false;
        }
        // Read every time: an edit since the last read can rename, add or move benchmarks, and the ranges read before would then run
        // the wrong benchmark or none. The language worker keeps each project's list until its source changes, so this is quick.
        try
        {
            await CatalogAsync(_host.Lifetime);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _host.ReportStatus("The benchmarks could not be read: " + exception.Message);
            return false;
        }
        if (BenchmarkCatalogQuery.At(_catalog, path, line) is not { } found)
        {
            _host.ReportStatus("The caret is in no benchmark: put it in a [Benchmark] method, or in its class to run them all");
            return false;
        }
        IsOpen = true;
        await EnsureHistoryAsync();
        var filters = found.Method is { } method ? [BenchmarkCatalogQuery.MethodFilter(found.Class, method)] : BenchmarkCatalogQuery.ClassFilters(_catalog, found.Class);
        await RunAsync(found.Class.ProjectPath, filters);
        return true;
    }

    /// <summary>A run the user started: warned first when the project turns optimisation off or a program is being debugged.</summary>
    private async Task RunAsync(string projectPath, IReadOnlyList<string> filters)
    {
        if (IsRunning) return;
        if (await BenchmarkProjectFile.UnoptimisedReasonAsync(projectPath, _host.Lifetime) is { } reason
            && !await _host.ConfirmAsync("Run benchmarks anyway?", reason + " The run will most likely stop with that error. Run it anyway?"))
            return;
        if (_host.IsDebugging && !await _host.ConfirmAsync("Run benchmarks while debugging?",
                "A program is being debugged in WpfStudio. It and the debugger compete with the benchmarks for the machine, so the numbers will be noisier than usual. Run the benchmarks anyway?"))
            return;
        Error = null;
        _host.ShowOutput();
        try
        {
            await Start(projectPath, filters, SelectedJob.Value, Memory, null).Completion;
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
        }
    }

    /// <summary>
    /// Starts a run and returns at once with its id. The window and the agents' tools start runs through here, so that one goes at a time
    /// and each lands in the history and the table.
    /// </summary>
    /// <exception cref="InvalidOperationException">A run is going on, or no solution is open.</exception>
    public BenchmarkRunStart Start(string projectPath, IReadOnlyList<string> filters, BenchmarkJob job, bool memory, Action<string>? line)
    {
        if (IsRunning) throw new InvalidOperationException("Benchmarks are already running. Wait for them to finish, or cancel them.");
        if (_host.WorkspacePath is not { } workspace || SolutionDirectory is not { } folder) throw new InvalidOperationException("Open a solution to run its benchmarks.");
        var runs = BenchmarkRunner.RunsDirectory(folder);
        var known = _runs;
        var id = BenchmarkCommandLine.RunId(DateTimeOffset.Now, name => known.Any(run => run.Id == name) || Directory.Exists(Path.Combine(runs, name)));
        var request = new BenchmarkRunRequest(projectPath, folder, filters, job, memory, BenchmarkCatalogQuery.Baselines(_catalog, projectPath), id);
        _stop = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        RunningId = id;
        RunningProject = projectPath;
        RunningSince = DateTimeOffset.Now;
        IsRunning = true;
        Status = $"Running {Path.GetFileNameWithoutExtension(projectPath)}: {string.Join(", ", filters)} ({BenchmarkCommandLine.JobArgument(job)} job)…";
        return new(id, RunCoreAsync(workspace, request, line, _stop.Token));
    }

    private async Task<BenchmarkRunRecord> RunCoreAsync(string workspace, BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken)
    {
        var startedAt = RunningSince ?? DateTimeOffset.Now;
        BenchmarkRunRecord Unrun(string note, bool cancelled = false) =>
            new(request.RunId!, startedAt, request.ProjectPath, request.Filters, request.Job, request.Memory, DateTimeOffset.Now - startedAt, cancelled, null, [], Note: note);
        BenchmarkRunOutcome? outcome = null;
        BenchmarkRunRecord record;
        try
        {
            outcome = await _host.RunAsync(request, line, cancellationToken);
            record = outcome?.Run ?? Unrun("Nothing ran: another operation holds the workspace, or saving the documents was cancelled.");
        }
        catch (OperationCanceledException)
        {
            record = Unrun("The run was cancelled.", cancelled: true);
        }
        catch (Exception exception)
        {
            record = Unrun("The run could not start: " + exception.Message);
        }
        finally
        {
            _stop?.Dispose();
            _stop = null;
            RunningId = null;
            RunningProject = null;
            RunningSince = null;
            IsRunning = false;
        }
        if (outcome is not null)
        {
            try
            {
                var runs = await _history.AddAsync(workspace, record, CancellationToken.None);
                if (workspace == _host.WorkspacePath)
                {
                    _runs = runs;
                    _historyFor = workspace;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Error = "The run could not be kept in the history: " + exception.Message;
            }
        }
        if (workspace == _host.WorkspacePath) ShowRuns(outcome is null ? SelectedRun?.Run.Id : record.Id);
        Status = Summary(record);
        if (outcome is null || record.Note is not null) Error ??= record.Note;
        _host.ReportStatus(Status);
        return record;
    }

    private string Summary(BenchmarkRunRecord run)
    {
        if (run.Cancelled) return "The benchmarks were cancelled";
        if (run.Results.Count == 0) return "The run measured nothing";
        var comparison = SelectedRun?.Run.Id == run.Id ? _comparison : null;
        var measured = run.Results.Count == 1 ? "1 benchmark" : $"{run.Results.Count} benchmarks";
        if (comparison?.Against is null) return $"Measured {measured} in {run.Duration.TotalSeconds:0} s";
        return $"Measured {measured} in {run.Duration.TotalSeconds:0} s: {comparison.Slower} slower, {comparison.Faster} faster, {comparison.MoreAllocations} allocating more";
    }

    // ------------------------------------------------------------------ History and results

    public ObservableCollection<BenchmarkRunChoice> Runs { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TogglePinCommand), nameof(CopyMarkdownCommand), nameof(ExportCsvCommand))]
    [NotifyPropertyChangedFor(nameof(HasRun), nameof(PinText), nameof(RunNote))]
    public partial BenchmarkRunChoice? SelectedRun { get; set; }

    partial void OnSelectedRunChanged(BenchmarkRunChoice? value) => RefreshResults();

    public bool HasRun => SelectedRun is not null;
    public string PinText => SelectedRun?.Run.Pinned == true ? "Unpin baseline" : "Pin as baseline";
    /// <summary>Why the selected run measured nothing, or what else it says.</summary>
    public string? RunNote => SelectedRun?.Run.Note;

    public ObservableCollection<BenchmarkResultLine> Results { get; } = [];

    [ObservableProperty]
    public partial BenchmarkResultLine? SelectedResult { get; set; }

    partial void OnSelectedResultChanged(BenchmarkResultLine? value) => RefreshChart();

    /// <summary>What the comparison found, in a line.</summary>
    [ObservableProperty]
    public partial string Comparison { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<BenchmarkChartPoint> ChartPoints { get; set; } = [];

    [ObservableProperty]
    public partial string ChartTitle { get; set; } = "";

    /// <summary>The history of the open solution, read once.</summary>
    public async Task<IReadOnlyList<BenchmarkRunRecord>> EnsureHistoryAsync()
    {
        var workspace = _host.WorkspacePath;
        if (workspace is null) return [];
        if (_historyFor == workspace) return _runs;
        IReadOnlyList<BenchmarkRunRecord> runs;
        try
        {
            runs = await _history.LoadAsync(workspace, _host.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Error = "The benchmark history could not be read: " + exception.Message;
            runs = [];
        }
        if (workspace != _host.WorkspacePath) return runs;
        _runs = runs;
        _historyFor = workspace;
        ShowRuns(SelectedRun?.Run.Id);
        return _runs;
    }

    private void ShowRuns(string? select)
    {
        Runs.Clear();
        foreach (var run in _runs) Runs.Add(new BenchmarkRunChoice(run));
        var chosen = Runs.FirstOrDefault(choice => choice.Run.Id == select) ?? Runs.FirstOrDefault();
        if (ReferenceEquals(chosen, SelectedRun)) RefreshResults();
        else SelectedRun = chosen;
    }

    private void RefreshResults()
    {
        var selected = SelectedResult?.Result;
        Results.Clear();
        _comparison = null;
        if (SelectedRun?.Run is not { } run)
        {
            Comparison = "";
            RefreshChart();
            return;
        }
        var comparison = _comparison = BenchmarkComparer.Compare(run, _runs, SelectedCompare.Value, SelectedThreshold.Value);
        foreach (var result in run.Results) Results.Add(new BenchmarkResultLine(result, comparison.Of(result)));
        foreach (var removed in comparison.Changes.Where(change => change.Kind == BenchmarkChangeKind.Removed)) Results.Add(new BenchmarkResultLine(removed.Result, removed, measured: false));
        Comparison = comparison.Against is not { } against
            ? SelectedCompare.Value == BenchmarkCompareMode.Baseline ? "No baseline is pinned for this project: pin a run to compare with it." : "There is no earlier run of these benchmarks to compare with."
            : $"Against {(comparison.Mode == BenchmarkCompareMode.Baseline ? "the pinned baseline" : "the previous run")} of {against.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}: "
              + $"{comparison.Slower} slower, {comparison.Faster} faster, {comparison.MoreAllocations} allocating more (beyond {BenchmarkFormat.Percent(comparison.Threshold).TrimStart('+')} and the error).";
        SelectedResult = Results.FirstOrDefault(line => line.Result.Key == selected?.Key && line.Result.Job == selected.Job)
            ?? Results.FirstOrDefault(line => line.Result.Key == selected?.Key) ?? Results.FirstOrDefault();
        RefreshChart();
    }

    private void RefreshChart()
    {
        if (SelectedResult is not { Measured: true } line || SelectedRun?.Run is not { } run)
        {
            ChartPoints = [];
            ChartTitle = "";
            return;
        }
        var points = BenchmarkHistory.Of(_runs.Where(other => string.Equals(other.ProjectPath, run.ProjectPath, StringComparison.OrdinalIgnoreCase)), line.Result)
            .Where(pair => pair.Result.MeanNs is not null)
            .Select(pair => new BenchmarkChartPoint(pair.Result.MeanNs!.Value, pair.Result.ErrorNs ?? 0, pair.Run.StartedAt.ToLocalTime().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture),
                pair.Run.Id == run.Id, pair.Run.Pinned))
            .ToArray();
        ChartPoints = points;
        ChartTitle = $"{line.Method}{(line.Parameters.Length == 0 ? "" : " (" + line.Parameters + ")")}: mean of the last {points.Length} run{(points.Length == 1 ? "" : "s")}, error shaded";
    }

    [RelayCommand]
    private async Task OpenResultAsync(BenchmarkResultLine? line)
    {
        if (line is null || SelectedRun?.Run is not { } run) return;
        if (BenchmarkCatalogQuery.Of(_catalog, run.ProjectPath, line.Result) is not { } found)
        {
            Status = $"{line.Method} is not among the benchmarks the source has now";
            return;
        }
        IsOpen = false;
        await _host.OpenAsync(found.Method.Path, found.Method.Line, found.Method.Column);
    }

    [RelayCommand(CanExecute = nameof(HasRun))]
    private async Task TogglePinAsync()
    {
        if (SelectedRun?.Run is not { } run || _host.WorkspacePath is not { } workspace) return;
        try
        {
            _runs = await _history.PinAsync(workspace, run.Id, !run.Pinned, _host.Lifetime);
            ShowRuns(run.Id);
            Status = run.Pinned ? "The run is no longer the baseline" : "Later runs of this project can be compared with this one: choose Pinned baseline";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Error = "The baseline could not be changed: " + exception.Message;
        }
    }

    /// <summary>The selected run as a GitHub Markdown table, for a pull request.</summary>
    [RelayCommand(CanExecute = nameof(HasRun))]
    private void CopyMarkdown()
    {
        if (SelectedRun?.Run is not { } run) return;
        Status = _host.CopyText(BenchmarkExport.ToMarkdown(run, _comparison)) ? "Copied the results as a Markdown table" : "The clipboard is in use by another program; try again";
    }

    [RelayCommand(CanExecute = nameof(HasRun))]
    private async Task ExportCsvAsync()
    {
        if (SelectedRun?.Run is not { } run) return;
        var comparison = _comparison;
        if (await _host.PickSavePathAsync("Save the results as CSV", "CSV files (*.csv)|*.csv", $"benchmarks-{run.Id}.csv") is not { } path) return;
        try
        {
            await File.WriteAllTextAsync(path, BenchmarkExport.ToCsv(run, comparison), _host.Lifetime);
            Status = "Saved " + Path.GetFileName(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "The results could not be saved: " + exception.Message;
        }
    }

    // ------------------------------------------------------------------ The agents' tools

    /// <summary>Stops the run with this id. False when it is not going on.</summary>
    public bool CancelRun(string runId)
    {
        if (!IsRunning || RunningId != runId) return false;
        Cancel();
        return true;
    }
}

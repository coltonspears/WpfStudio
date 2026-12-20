using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Workspace.Coverage;

namespace WpfStudio.App.Features.Coverage;

/// <summary>
/// Code coverage in the Tests pane: runs tests with coverage, merges what they wrote, and shows it as a summary by assembly, namespace, type and
/// method, and in the editor's margin. The last result of each workspace is kept in the data folder and shown again when it opens.
/// </summary>
public sealed partial class CoverageViewModel : ObservableObject
{
    public static IReadOnlyList<string> SortOrders { get; } = ["Name", "Least covered first", "Most lines not covered first"];
    // Git is asked about this many changed files at most; a branch with more is summed from those.
    private const int ChangedFilesLimit = 300;

    private readonly IWorkbenchHost _host;
    private readonly TestsViewModel _tests;
    private readonly IFileDialogService _files;
    private readonly GitService _git;
    private readonly CoverageStore _store;
    private IReadOnlyList<CoverageNode> _roots = [];
    private ChangedCoverage _changed = ChangedCoverage.None;
    // The result whose changed lines were asked for, so that Git is asked once for each.
    private CoverageResult? _changesFor;
    private string? _workspacePath;
    // Cancelled when the result or the workspace is replaced, so that work for the old one does not land on the new one.
    private CancellationTokenSource _work = new();
    private int _editCheck;
    private Task _saving = Task.CompletedTask;

    public CoverageViewModel(IWorkbenchHost host, TestsViewModel tests, IFileDialogService files, GitService git, IMessenger messenger, string dataDirectory)
    {
        _host = host;
        _tests = tests;
        _files = files;
        _git = git;
        _store = new(dataDirectory);
        messenger.Register<CoverageViewModel, WorkspaceChangedMessage>(this, static (coverage, message) => coverage.WorkspaceChanged(message.Workspace?.Path));
        messenger.Register<CoverageViewModel, DocumentSavedMessage>(this, static (coverage, _) => coverage.CheckEdits());
        tests.PropertyChanged += TestsChanged;
        // Created once the Tests pane or a command first needs it, which can be after the workspace opened.
        WorkspaceChanged(host.WorkspacePath);
    }

    /// <summary>What the editors are to show changed: a new result, none, or the margin turned on or off.</summary>
    public event Action? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(IsBadgeShown), nameof(BadgeText))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(ClearCommand))]
    public partial CoverageResult? Result { get; private set; }

    public bool HasResult => Result is not null;

    /// <summary>True while the summary covers the list of tests in the pane.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBadgeShown))]
    public partial bool IsOpen { get; set; }

    /// <summary>While the tests are shown, a small button says there is coverage and opens it.</summary>
    public bool IsBadgeShown => HasResult && !IsOpen;
    public string BadgeText => Result is { } result ? "Coverage " + CoverageCounts.Format(result.Counts.Percent) : "";

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            UpdateHeader();
            ReadChangesIfNeeded();
        }
    }

    /// <summary>Whether the editor's margin shows which lines ran.</summary>
    [ObservableProperty]
    public partial bool ShowInEditor { get; set; } = true;

    partial void OnShowInEditorChanged(bool value) => Changed?.Invoke();

    /// <summary>The reports are being merged, or the last result read.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>"78% of lines covered (1,234 of 1,580) · 64% of branches".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>When the run was and which collector measured it.</summary>
    [ObservableProperty]
    public partial string RunInfo { get; private set; } = "";

    /// <summary>Which covered files were edited since the run, whose lines may have moved.</summary>
    [ObservableProperty]
    public partial string EditedNote { get; private set; } = "";

    /// <summary>How much of what was changed since the last commit is covered.</summary>
    [ObservableProperty]
    public partial string ChangedNote { get; private set; } = "";

    /// <summary>Why some test project has no coverage, one reason a line.</summary>
    [ObservableProperty]
    public partial string Notes { get; private set; } = "";

    /// <summary>Shown instead of the summary when there is none.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "Run tests with coverage to see which lines they reach. The Tests pane's coverage button runs the selected tests, or all of them.";

    public BulkObservableCollection<CoverageNode> Rows { get; } = [];

    [ObservableProperty]
    public partial object? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ApplyFilter();

    [ObservableProperty]
    public partial bool HideCovered { get; set; }

    partial void OnHideCoveredChanged(bool value) => ApplyFilter();

    /// <summary>Only what holds changed lines that did not run.</summary>
    [ObservableProperty]
    public partial bool OnlyUncoveredChanges { get; set; }

    partial void OnOnlyUncoveredChangesChanged(bool value)
    {
        ReadChangesIfNeeded();
        ApplyFilter();
    }

    [ObservableProperty]
    public partial string SortOrder { get; set; } = SortOrders[0];

    partial void OnSortOrderChanged(string value) => ApplyFilter();

    /// <summary>The coverage the editor of <paramref name="path"/> shows, or null for none.</summary>
    public FileCoverage? ForEditor(string path) => ShowInEditor && Result is { } result ? result.For(path) : null;

    // ------------------------------------------------------------------ Running

    private bool CanRun() => !_tests.IsHostBusy;

    private void TestsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TestsViewModel.IsHostBusy)) return;
        RunCommand.NotifyCanExecuteChanged();
        RunAllCommand.NotifyCanExecuteChanged();
        RunFailedCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The selected tests in the Tests pane, or all of them when none is selected.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAsync() => CollectAsync(() => _tests.RunWithCoverageAsync(_tests.Selected));

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAllAsync() => CollectAsync(() => _tests.RunWithCoverageAsync(null));

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunFailedAsync() => CollectAsync(_tests.RunFailedWithCoverageAsync);

    /// <summary>The test around the line, or the tests of the file, with coverage.</summary>
    public Task RunAtAsync(string path, int line) => CollectAsync(() => _tests.RunAtWithCoverageAsync(path, line));

    private Task CollectAsync(Func<Task<TestsViewModel.CoverageCollection?>> run) => _host.GuardAsync(async () =>
    {
        var workspace = _host.WorkspacePath;
        var collection = await run();
        if (collection is null || workspace is null || !string.Equals(workspace, _host.WorkspacePath, StringComparison.OrdinalIgnoreCase)) return;
        if (collection.IsCancelled)
        {
            _host.ReportStatus("Test run cancelled. The coverage shown is from before it.");
            return;
        }
        var notes = collection.Runs.Select(run => run.Coverage.Choice.Problem).Where(problem => problem.Length > 0).Distinct().ToList();
        foreach (var (project, coverage) in collection.Runs)
            if (coverage.Choice.Collector is not null && coverage.Reports.Count == 0) notes.Add($"{Path.GetFileNameWithoutExtension(project)} wrote no coverage. Output says why.");
        var reports = collection.Runs.SelectMany(run => run.Coverage.Reports).ToArray();
        if (reports.Length == 0)
        {
            // What was shown stays, with the reason this run added nothing.
            Notes = string.Join(Environment.NewLine, notes);
            IsOpen = true;
            _host.ReportStatus("No coverage was collected. " + (notes.Count > 0 ? notes[0] : "Output says why."));
            return;
        }
        var collector = string.Join(" and ", collection.Runs.Where(run => run.Coverage.Reports.Count > 0).Select(run => run.Coverage.Choice.Description).Distinct());
        var files = _host.WorkspaceFiles;
        var token = Restart();
        CoverageResult result;
        IsBusy = true;
        try
        {
            result = await Task.Run(() => CoverageMerger.Merge(reports, new CoveragePathMapper(files), collector, DateTimeOffset.Now, cancellationToken: token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            EndBusy(token);
        }
        if (token.IsCancellationRequested) return;
        Apply(result, notes);
        IsOpen = true;
        _saving = _store.SaveAsync(workspace, result, notes, _host.Lifetime);
        _saving.Forget(exception => _host.ReportStatus("The coverage could not be kept for next time: " + exception.Message));
    });

    // ------------------------------------------------------------------ The result

    private CancellationToken Restart()
    {
        // Not disposed: work that already holds its token only asks whether it was cancelled.
        _work.Cancel();
        _work = new();
        IsBusy = false;
        return _work.Token;
    }

    /// <summary>Work that was replaced leaves the busy bar to the work that replaced it.</summary>
    private void EndBusy(CancellationToken token)
    {
        if (token == _work.Token) IsBusy = false;
    }

    private void WorkspaceChanged(string? path)
    {
        if (string.Equals(path, _workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        _workspacePath = path;
        var token = Restart();
        Show(null, []);
        IsOpen = false;
        if (path is null) return;
        LoadAsync(path, token).Forget(exception => _host.ReportStatus("The last coverage could not be read: " + exception.Message));
    }

    private async Task LoadAsync(string path, CancellationToken token)
    {
        var files = _host.WorkspaceFiles;
        IsBusy = true;
        try
        {
            var loaded = await Task.Run(() => _store.LoadAsync(path, files, token), token);
            if (loaded is not { } found || token.IsCancellationRequested) return;
            Apply(found.Result, found.Notes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            EndBusy(token);
        }
    }

    private void Apply(CoverageResult result, IReadOnlyList<string> notes)
    {
        Show(result, notes);
        CheckEdits();
        ReadChangesIfNeeded();
    }

    private void Show(CoverageResult? result, IReadOnlyList<string> notes)
    {
        Result = result;
        _changed = ChangedCoverage.None;
        ChangedNote = "";
        EditedNote = "";
        Notes = string.Join(Environment.NewLine, notes);
        _roots = result is null ? [] : BuildTree(result);
        SelectedRow = null;
        ApplyFilter();
        UpdateHeader();
        Changed?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(HasResult))]
    private void Clear()
    {
        Restart();
        Show(null, []);
        if (_workspacePath is { } path) DeleteAfterSaveAsync(path, _saving).Forget(exception => _host.ReportStatus("The kept coverage could not be deleted: " + exception.Message));
    }

    /// <summary>A result still being written would otherwise come back the next time the solution opens.</summary>
    private async Task DeleteAfterSaveAsync(string path, Task saving)
    {
        try
        {
            await saving;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        _store.Delete(path);
    }

    [RelayCommand]
    private void ShowSummary() => IsOpen = true;

    [RelayCommand]
    private void HideSummary() => IsOpen = false;

    [RelayCommand]
    private void ToggleEditor() => ShowInEditor = !ShowInEditor;

    [RelayCommand]
    private void ClearFilter()
    {
        Filter = "";
        HideCovered = false;
        OnlyUncoveredChanges = false;
    }

    private void UpdateHeader()
    {
        if (Result is not { } result)
        {
            Summary = "";
            RunInfo = "";
            return;
        }
        var counts = result.Counts;
        Summary = $"{CoverageCounts.Format(counts.Percent)} of lines covered ({counts.Covered:N0} of {counts.Coverable:N0})"
            + (counts.BranchPercent is { } branches ? $" · {CoverageCounts.Format(branches)} of branches" : "");
        RunInfo = $"Ran {Age(result.RanAt)} with {result.Collector}";
    }

    internal static string Age(DateTimeOffset ranAt)
    {
        var age = DateTimeOffset.Now - ranAt;
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return age.Minutes == 1 ? "a minute ago" : $"{age.Minutes} minutes ago";
        if (age < TimeSpan.FromDays(1)) return (int)age.TotalHours == 1 ? "an hour ago" : $"{(int)age.TotalHours} hours ago";
        if (age < TimeSpan.FromDays(2)) return "yesterday";
        return age < TimeSpan.FromDays(7) ? $"{(int)age.TotalDays} days ago" : "on " + ranAt.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>Compares the covered files with what they were when the run ended: open ones by their editor's text, the others on disk.</summary>
    private void CheckEdits()
    {
        if (Result is not { } result) return;
        CheckEditsAsync(result, ++_editCheck, _host.OpenDocumentTexts(), _work.Token).Forget();
    }

    private async Task CheckEditsAsync(CoverageResult result, int check, IReadOnlyDictionary<string, string> open, CancellationToken token)
    {
        string[] edited;
        try
        {
            edited = await Task.Run(() => result.Files.Where(file => file.Stamp is { } stamp && IsEdited(file.Path, stamp, open)).Select(file => file.Path).ToArray(), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        // A later save asked again, or the result was replaced.
        if (check != _editCheck || !ReferenceEquals(result, Result)) return;
        EditedNote = edited.Length == 0 ? ""
            : edited.Length == 1 ? $"{Path.GetFileName(edited[0])} was edited since this run, so its lines may have moved."
            : $"{edited.Length:N0} files were edited since this run, so their lines may have moved.";
    }

    private static bool IsEdited(string path, FileStamp stamp, IReadOnlyDictionary<string, string> open)
    {
        if (open.TryGetValue(path, out var text)) return CoverageText.Hash(text) != stamp.TextHash;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return true;
            // Untouched since: no need to read it.
            if (info.Length == stamp.Length && info.LastWriteTimeUtc.Ticks == stamp.LastWriteUtcTicks) return false;
            return CoverageText.Hash(File.ReadAllText(path)) != stamp.TextHash;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // ------------------------------------------------------------------ Changed lines

    /// <summary>Asks Git what changed since the last commit, once per result and only when someone looks.</summary>
    private void ReadChangesIfNeeded()
    {
        if (Result is not { } result || ReferenceEquals(_changesFor, result) || !(IsOpen || OnlyUncoveredChanges) || _workspacePath is not { } workspace) return;
        _changesFor = result;
        var token = _work.Token;
        ReadChangesAsync(result, workspace, token).Forget(exception => ChangedNote = "Changed lines are not known: " + exception.Message);
    }

    private async Task ReadChangesAsync(CoverageResult result, string workspace, CancellationToken token)
    {
        try
        {
            var snapshot = await _git.LoadAsync(workspace, token, historyLimit: 1);
            if (snapshot.Root is not { } root || token.IsCancellationRequested) return;
            var pass = new GitService.FileBasePass();
            var changed = new Dictionary<string, IReadOnlyCollection<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var change in snapshot.Changes.Where(change => change.WorkTreeStatus != 'D' && change.IndexStatus != 'D').Take(ChangedFilesLimit))
            {
                var path = Path.GetFullPath(Path.Combine(root, change.Path));
                if (result.For(path) is null) continue;
                var gitBase = await _git.GetFileBaseAsync(path, token, pass);
                // A binary or very large committed file is not compared, as in the editor's change margin.
                if (gitBase is null || gitBase.IsTracked && gitBase.HeadText is null && gitBase.HeadCommit is not null) continue;
                var text = await File.ReadAllTextAsync(path, token);
                var lines = await Task.Run(() => LineChanges.Compute(gitBase.IsTracked ? gitBase.HeadText ?? "" : null, text)
                    .Where(line => line.Kind != LineChangeKind.Deleted).SelectMany(line => Enumerable.Range(line.StartLine, line.LineCount)).ToArray(), token);
                if (lines.Length > 0) changed[path] = lines;
            }
            if (token.IsCancellationRequested || !ReferenceEquals(result, Result)) return;
            _changed = result.CoverChanges(changed);
            ChangedNote = _changed.Describe();
            if (OnlyUncoveredChanges) ApplyFilter();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    // ------------------------------------------------------------------ The summary

    private static IReadOnlyList<CoverageNode> BuildTree(CoverageResult result)
    {
        bool IsLocal(string path) => result.For(path)?.IsLocal == true;
        var roots = new List<CoverageNode>();
        foreach (var assembly in result.Assemblies)
        {
            var root = new CoverageNode(CoverageNodeKind.Assembly, assembly.Name, assembly.Counts);
            foreach (var group in assembly.Types.GroupBy(type => type.Namespace))
            {
                var types = group.Select(type =>
                {
                    var first = type.Methods.FirstOrDefault(method => IsLocal(method.Path));
                    var part = type.Parts.FirstOrDefault(part => IsLocal(part.Path));
                    var node = new CoverageNode(CoverageNodeKind.Type, type.Name, type.Counts, path: first?.Path ?? part?.Path,
                        line: first?.FirstLine ?? (part?.Lines.Count > 0 ? part.Lines[0].Number : 1), files: type.Parts.Select(part => part.Path).ToArray());
                    node.All.AddRange(type.Methods.Select(method => new CoverageNode(CoverageNodeKind.Method, method.Name, method.Counts, method.Signature,
                        IsLocal(method.Path) ? method.Path : null, method.FirstLine, [method.Path])));
                    return node;
                }).ToList();
                var space = new CoverageNode(CoverageNodeKind.Namespace, group.Key.Length == 0 ? "(no namespace)" : group.Key, types.Aggregate(default(CoverageCounts), (sum, type) => sum + type.Counts));
                space.All.AddRange(types);
                root.All.Add(space);
            }
            roots.Add(root);
        }
        return roots;
    }

    private void ApplyFilter()
    {
        var terms = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var changed = OnlyUncoveredChanges ? _changed.FilesWithUncoveredChanges : null;
        bool Keeps(CoverageNode row) => (!HideCovered || !row.IsComplete) && (changed is null || row.Files.Any(changed.Contains));
        static bool Has(CoverageNode row, string term) => row.Name.Contains(term, StringComparison.OrdinalIgnoreCase);
        var shown = new List<CoverageNode>();
        foreach (var assembly in _roots)
        {
            var spaces = new List<CoverageNode>();
            foreach (var space in assembly.All)
            {
                var types = new List<CoverageNode>();
                foreach (var type in space.All)
                {
                    if (!Keeps(type)) continue;
                    // The type, its namespace or its assembly can match a term; else only the methods that match all of them are shown.
                    bool isMatch = terms.All(term => Has(type, term) || Has(space, term) || Has(assembly, term));
                    var methods = type.All.Where(method => Keeps(method) && (isMatch || terms.All(term => Has(method, term) || Has(type, term) || Has(space, term) || Has(assembly, term)))).ToList();
                    if (!isMatch && methods.Count == 0) continue;
                    Fill(type.Children, methods);
                    types.Add(type);
                }
                Fill(space.Children, types);
                if (types.Count > 0) spaces.Add(space);
            }
            Fill(assembly.Children, spaces);
            if (spaces.Count > 0) shown.Add(assembly);
        }
        Fill(Rows, shown);
        Message = Result is null ? "Run tests with coverage to see which lines they reach. The Tests pane's coverage button runs the selected tests, or all of them."
            : shown.Count == 0 ? "Nothing matches the filter." : "";
    }

    private void Fill(BulkObservableCollection<CoverageNode> shown, List<CoverageNode> rows)
    {
        Comparison<CoverageNode> order = SortOrder == SortOrders[1] ? (a, b) => a.Percent != b.Percent ? a.Percent.CompareTo(b.Percent) : b.Counts.Uncovered.CompareTo(a.Counts.Uncovered)
            : SortOrder == SortOrders[2] ? (a, b) => a.Counts.Uncovered != b.Counts.Uncovered ? b.Counts.Uncovered.CompareTo(a.Counts.Uncovered) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
            : (a, b) => a.Kind == CoverageNodeKind.Method && b.Kind == CoverageNodeKind.Method ? a.Line.CompareTo(b.Line) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        rows.Sort(order);
        if (!shown.SequenceEqual(rows)) shown.ReplaceAll(rows);
    }

    /// <summary>Opens the type or method. Rows that stand for more than one place open nothing; the tree opens them instead.</summary>
    [RelayCommand]
    private Task OpenAsync(CoverageNode? row) => _host.GuardAsync(async () =>
    {
        if (row is null || row.Kind is CoverageNodeKind.Assembly or CoverageNodeKind.Namespace) return;
        if (row.Path is not { } path)
        {
            _host.ReportStatus($"The source of {row.Name} is not on this machine");
            return;
        }
        await _host.NavigateAsync(path, Math.Max(1, row.Line), 1);
    });

    // ------------------------------------------------------------------ Export

    [RelayCommand(CanExecute = nameof(HasResult))]
    private Task ExportAsync() => _host.GuardAsync(async () =>
    {
        if (Result is not { } result) return;
        var name = (_workspacePath is null ? "coverage" : Path.GetFileNameWithoutExtension(_workspacePath) + "-coverage");
        var path = await _files.SaveFileAsync("Export coverage", "Cobertura XML|*.xml|HTML summary|*.html", name);
        if (path is null) return;
        bool isHtml = Path.GetExtension(path).Equals(".html", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".htm", StringComparison.OrdinalIgnoreCase);
        var title = "Coverage of " + (_workspacePath is null ? "the solution" : Path.GetFileNameWithoutExtension(_workspacePath));
        await Task.Run(() =>
        {
            using var stream = File.Create(path);
            if (!isHtml)
            {
                CoverageExport.WriteCobertura(result, stream);
                return;
            }
            using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
            CoverageExport.WriteHtml(result, writer, title);
        });
        _host.ReportStatus($"Coverage exported to {path}");
    });
}

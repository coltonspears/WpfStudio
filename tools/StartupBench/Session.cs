using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core.Threading;
using WpfStudio.Workspace;

/// <summary>The tabs and the project XAML scan of one start, reacting to the client's events as the shell's own do.</summary>
internal sealed class Session(WorkspaceClient client, Timeline timeline, CancellationToken token)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2.5);
    // Stands in for the UI thread: what the client's events start runs there one after another, and never on the thread that raised them.
    private readonly TaskScheduler _dispatcher = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
    private readonly List<OpenTab> _tabs = [];
    private readonly SerialDebouncedWork _scan = new(token);
    private int _synchronizing;
    private int _xamlFiles;
    private (string Path, string Project)? _elsewhere;
    private (OpenTab Tab, double OpenedMs)? _later;

    public WorkspaceClient Client => client;
    public Timeline Timeline => timeline;
    public CancellationToken Token => token;

    public void Post(Action action) => Task.Factory.StartNew(action, token, TaskCreationOptions.DenyChildAttach, _dispatcher);

    /// <summary>Opens the tabs a developer would have open: XAML views with their code-behind, and other C# files, spread over the solution.</summary>
    public async Task OpenAsync(WorkspaceSnapshot snapshot, int count)
    {
        var files = snapshot.Projects.SelectMany(project => project.Files.Where(file => !file.IsGenerated).Select(file => (file.Path, Project: project.ProjectPath, file.Kind)))
            .DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var xaml = files.Where(file => HasExtension(file.Path, ".xaml")).ToArray();
        var code = files.Where(file => file.Kind == "Compile" && HasExtension(file.Path, ".cs") && !HasExtension(file.Path, ".xaml.cs")).ToArray();
        _xamlFiles = xaml.Length;
        var chosen = new List<(string Label, string Path, string Project)>();
        int views = count / 3;
        foreach (var (file, index) in Spread(xaml, views))
        {
            chosen.Add(($"xaml {index}", file.Path, file.Project));
            if (File.Exists(file.Path + ".cs")) chosen.Add(($"code-behind {index}", file.Path + ".cs", file.Project));
        }
        foreach (var (file, index) in Spread(code, Math.Max(0, count - chosen.Count)))
            chosen.Add(($"C# {index}", file.Path, file.Project));
        foreach (var (label, path, project) in chosen)
            _tabs.Add(new(this, label, path, await File.ReadAllTextAsync(path, token), project));
        // A file whose project no open tab had a reason to compile.
        var used = chosen.Select(file => file.Project).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unused = code.Where(file => !used.Contains(file.Project)).ToArray();
        if (unused.Length > 0) _elsewhere = (unused[unused.Length / 2].Path, unused[unused.Length / 2].Project);
        client.SemanticStateChanged += ModelChanged;
        foreach (var tab in _tabs)
            tab.Open();
        RequestScan();
    }

    /// <summary>Opens one more C# file some time after the others, from a project that none of them is in.</summary>
    public void OpenLater(TimeSpan delay) => timeline.Track(async () =>
    {
        if (_elsewhere is not { } file)
        {
            timeline.Note("Every project with C# files has a tab open, so no file was opened later.");
            return;
        }
        await Task.Delay(delay, token);
        var tab = new OpenTab(this, "opened later", file.Path, await File.ReadAllTextAsync(file.Path, token), file.Project);
        _later = (tab, timeline.Now);
        tab.Open();
    });

    private static bool HasExtension(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(T File, int Index)> Spread<T>(T[] files, int count) => files.Length == 0
        ? []
        : Enumerable.Range(0, count).Select(index => (int)((long)files.Length * (2 * index + 1) / (2 * count))).Distinct().Select((position, index) => (files[position], index));

    /// <summary>The background refresh of a saved model. The client replays the tabs and announces it, and they are analyzed again.</summary>
    public void Refresh(string solution) => timeline.Track(async () =>
    {
        await timeline.TimeAsync("background refresh", null, () => client.RefreshAsync(new(solution, "Debug"), token));
        RequestScan();
    });

    public Task<double> WhenQuietAsync() => timeline.WhenQuietAsync(Pause, token);

    private void ModelChanged(object? sender, EventArgs args)
    {
        // What the scan itself synchronizes does not start it again.
        if (Volatile.Read(ref _synchronizing) == 0) Post(RequestScan);
    }

    private void RequestScan() => timeline.Track(() => _scan.RunAsync(TimeSpan.FromMilliseconds(500), ScanAsync));

    // ProjectXamlAnalysisCoordinator: the C# buffers, then what changed on disk, then every page of every project.
    private async Task ScanAsync(CancellationToken cancellation)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            RefreshDiskDocumentsResult disk;
            Interlocked.Increment(ref _synchronizing);
            try
            {
                foreach (var tab in _tabs.Where(tab => !tab.IsXaml))
                    await timeline.TimeAsync("scan: C# tab synchronized", tab.Label, () => client.UpdateDocumentAsync(new(tab.Path, tab.Text, 1, Analyze: false), cancellation));
                disk = await timeline.TimeAsync("scan: files compared with the disk", null, () => client.RefreshAllDiskDocumentsAsync(cancellation));
            }
            finally
            {
                Interlocked.Decrement(ref _synchronizing);
            }
            if (disk.Accepted)
            {
                var overlays = _tabs.Where(tab => tab.IsXaml).Select(tab => new XamlDocumentOverlay(tab.Path, tab.Text, 1)).ToArray();
                var result = await timeline.TimeAsync("scan: project XAML analyzed", null, () => client.AnalyzeXamlProjectAsync(new(attempt, overlays), cancellation));
                if (result.Accepted)
                {
                    timeline.Mark("project XAML checked", $"{result.Files.Count(file => file.State == "Analyzed")} of {result.Files.Count} files analyzed");
                    return;
                }
            }
            await Task.Delay(500, cancellation);
        }
        timeline.Note("The project XAML scan was turned away three times.");
    }

    public Result Summarize(string label, string start, WorkspaceSnapshot snapshot, double quiet, double workerSeconds, long workerPeak, PerfMonitor perf)
    {
        var code = _tabs.Where(tab => !tab.IsXaml).ToArray();
        double connection = perf.Snapshot().Where(stat => stat.Area == PerfAreas.Wait && stat.Name.EndsWith("for the worker connection", StringComparison.Ordinal))
            .Select(stat => stat.MaxMilliseconds).DefaultIfEmpty().Max();
        double loaded = timeline.Steps.First(step => step.Name == "load").EndMs;
        return new(label, start, snapshot.Projects.Count, _tabs.Count, _tabs.Count(tab => tab.IsXaml), _xamlFiles,
            LoadedMs: loaded,
            FirstTabMs: Earliest(code.Select(tab => tab.FirstResult)),
            AllTabsMs: Latest(_tabs.Select(tab => tab.FirstResult)),
            SettledMs: Latest(_tabs.Select(tab => tab.LastResult)),
            FirstCountsMs: Earliest(code.Select(tab => tab.FirstCounts)),
            AllCountsMs: Latest(code.Select(tab => tab.FirstCounts)),
            XamlCheckedMs: timeline.Steps.Where(step => step.Name == "project XAML checked").Select(step => step.EndMs).DefaultIfEmpty(double.NaN).Max(),
            QuietMs: quiet,
            LaterTabMs: _later is { Tab.FirstResult: { } shown, OpenedMs: var opened } ? shown - opened : double.NaN,
            LongestConnectionWaitMs: connection,
            Analyses: _tabs.Sum(tab => tab.Analyses),
            Unanswered: _tabs.Count(tab => tab.FirstResult is null),
            WorkerCpuSeconds: workerSeconds,
            WorkerPeakMiB: workerPeak / 1048576,
            ErrorCodes: code.SelectMany(tab => tab.ErrorCodes).GroupBy(code => code).OrderBy(group => group.Key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count()));
    }

    private static double Earliest(IEnumerable<double?> times) => times.OfType<double>().DefaultIfEmpty(double.NaN).Min();
    private static double Latest(IEnumerable<double?> times) => times.OfType<double>().DefaultIfEmpty(double.NaN).Max();
}

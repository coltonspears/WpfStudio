using System.Collections.Concurrent;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>What the Tests pane needs from the shell beyond the workbench contract.</summary>
public interface ITestHost : IWorkbenchHost
{
    /// <summary>
    /// Saves, builds what <paramref name="targets"/> names and then runs <paramref name="run"/> with the configuration that was built, as
    /// one workspace operation that Stop ends. Nothing runs when a build fails or there is no target. The text
    /// <paramref name="run"/> returns becomes the status.
    /// </summary>
    /// <param name="configuration">The run setup's configuration, built and tested in place of the build toolbar's; null for the toolbar's.</param>
    Task RunTestsAsync(Func<CancellationToken, Task<IReadOnlyList<string>>> targets, Func<string, CancellationToken, Task<string>> run, CancellationToken cancel, string? configuration = null);
    /// <summary>False when no debugger can be used now; the person has been told why.</summary>
    Task<bool> PrepareDebuggerAsync();
    Task AttachDebuggerAsync(int processId, CancellationToken cancel);
    void AppendOutput(string text);
    /// <summary>Gives the language service the text of the open editors, which otherwise follows after a pause in typing.</summary>
    Task SyncEditorsAsync(CancellationToken cancel);
    /// <summary>Opens the line a stack frame names, or the method's declaration.</summary>
    Task OpenFrameAsync(StackFrameText frame);
    /// <summary>The outcomes shown above tests in the editor changed.</summary>
    void TestResultsChanged();
    /// <summary>The build configurations the solution has.</summary>
    IReadOnlyList<string> Configurations { get; }
    /// <summary>Where WpfStudio keeps its own state, outside every repository.</summary>
    string DataDirectory { get; }
    /// <summary>The configuration the build toolbar has chosen.</summary>
    string Configuration { get; }
    /// <summary>Asks for a settings file; null when the person cancelled.</summary>
    Task<string?> PickRunSettingsAsync(string? folder);
}

/// <summary>
/// The solution's tests and what they did when they last ran. The language worker finds them by their attributes, so they are listed
/// without a build; <c>dotnet test</c> runs them, and its results file says what happened.
/// </summary>
public sealed partial class TestsViewModel : ObservableObject
{
    /// <summary>
    /// Tests chosen by name, so that the same ones run again after the list was read anew. What is null stands for all there are. A
    /// <paramref name="Trait"/>, written as "Name: Value", chooses the tests that carry it. <paramref name="CaseFilter"/> narrows a
    /// method to one of its cases.
    /// </summary>
    private sealed record TestKey(string? ProjectPath = null, string? ClassName = null, string? Method = null, string? Trait = null, string? CaseFilter = null)
    {
        public bool Covers(TestNode test) => (ProjectPath is null || ProjectPath.Equals(test.ProjectPath, StringComparison.OrdinalIgnoreCase))
            && (ClassName is null || ClassName == test.Test.ClassName) && (Method is null || Method == test.Test.Method)
            && (Trait is null || test.Entry?.Traits is { } traits && traits.Any(trait => trait.ToString() == Trait));
    }

    /// <param name="IsCase">Runs one case of its test, whose other cases keep what they did.</param>
    private sealed record TestTarget(string Path, string? Filter, IReadOnlyList<TestNode> Tests, bool IsCase = false);

    private static readonly TestKey[] Everything = [new()];
    private readonly ITestHost _host;
    private readonly WorkspaceClient _workspace;
    private readonly BuildService _build;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly TimeProvider _time;
    private readonly List<TestNode> _all = [];
    // By class and method, because neither a lens nor a printed result says which project it is about.
    private readonly Dictionary<TestName, List<TestNode>> _byName = [];
    private IReadOnlyList<TestKey>? _last;
    private string? _workspacePath;
    private bool _isOutOfDate = true;
    private Task? _reading;

    public TestsViewModel(ITestHost host, WorkspaceClient workspace, BuildService build, IUiDispatcher dispatcher, IMessenger messenger, TimeProvider? time = null)
    {
        _host = host;
        _workspace = workspace;
        _build = build;
        _dispatcher = dispatcher;
        _messenger = messenger;
        _time = time ?? TimeProvider.System;
        messenger.Register<TestsViewModel, WorkspaceChangedMessage>(this, static (tests, message) => tests.WorkspaceChanged(message.Workspace));
        messenger.Register<TestsViewModel, DocumentSavedMessage>(this, static (tests, message) =>
        {
            tests.NoteChanged(message.Document.Path);
            if (message.Document.Extension == ".cs") tests.Invalidate();
        });
    }

    /// <summary>The rows at the top of the list: the projects with tests, each with its classes, or the groups <see cref="GroupBy"/> makes.</summary>
    public BulkObservableCollection<TestNode> Projects { get; } = [];

    /// <summary>The row selected in the tree, which publishes its selection as it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected))]
    [NotifyPropertyChangedFor(nameof(IsCaseSelected))]
    public partial object? SelectedRow { get; set; }

    public TestNode? Selected => SelectedRow as TestNode;

    partial void OnSelectedRowChanged(object? value) => ShowDetails();

    [ObservableProperty]
    public partial TestDetails? Details { get; private set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ApplyFilter();

    [ObservableProperty]
    public partial bool FailedOnly { get; set; }

    partial void OnFailedOnlyChanged(bool value) => ApplyFilter();

    /// <summary>What the tests did, in numbers, or why there are none.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial TestOutcome Outcome { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunFailedCommand))]
    public partial bool HasFailures { get; private set; }

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>True while the pane can be seen. The tests are only looked for then, or when some are to run.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    partial void OnIsShownChanged(bool value)
    {
        RefreshIfShown();
        if (value) EnsureRunSetupAsync().Forget(fault => _host.ReportStatus(fault.Message));
    }

    /// <summary>Another workspace operation is going on, which a run has to wait for.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(DebugCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFailedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunAgainCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunAffectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunCaseCommand))]
    [NotifyCanExecuteChangedFor(nameof(DebugCaseCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunUntilFailureCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckForFlakyTestsCommand))]
    public partial bool IsHostBusy { get; set; }

    // ------------------------------------------------------------------ Finding the tests

    private void WorkspaceChanged(WorkspaceSnapshot? workspace)
    {
        // The same workspace is also announced when its project files changed. The results stay then.
        if (!string.Equals(workspace?.Path, _workspacePath, StringComparison.OrdinalIgnoreCase))
        {
            _workspacePath = workspace?.Path;
            _all.Clear();
            _byName.Clear();
            _last = null;
            SelectedRow = null;
            ForgetChanges();
            _groups.Clear();
            ForgetRunSetup();
            ForgetPlaylists();
            RunAgainCommand.NotifyCanExecuteChanged();
            Publish();
        }
        Invalidate();
    }

    private void Invalidate()
    {
        _isOutOfDate = true;
        RefreshIfShown();
    }

    private void RefreshIfShown()
    {
        if (IsShown && _isOutOfDate && !IsRunning && _host.WorkspacePath is not null)
            _host.GuardAsync(() => ReadTestsAsync(_host.Lifetime)).Forget();
    }

    [RelayCommand]
    private Task RefreshAsync() => _host.GuardAsync(() =>
    {
        _isOutOfDate = true;
        return ReadTestsAsync(_host.Lifetime);
    });

    /// <summary>Reads which tests there are, unless nothing changed since. A change while they are read has them read again.</summary>
    private async Task ReadTestsAsync(CancellationToken token)
    {
        // It stays out of date, so the tests are read once the service is there.
        if (!_workspace.IsConnected)
        {
            Publish();
            return;
        }
        while (_isOutOfDate || _reading is not null)
        {
            if (_reading is null)
            {
                _isOutOfDate = false;
                _reading = ReadOnceAsync();
            }
            var reading = _reading;
            try
            {
                await reading.WaitAsync(token);
            }
            catch
            {
                if (reading.IsFaulted) _isOutOfDate = true;
                throw;
            }
            finally
            {
                if (reading.IsCompleted && ReferenceEquals(_reading, reading)) _reading = null;
            }
        }
    }

    private async Task ReadOnceAsync()
    {
        if (_host.WorkspacePath is not { } path)
        {
            Publish();
            return;
        }
        if (_all.Count == 0) Status = "Looking for tests…";
        IReadOnlyList<TestMethodEntry> tests;
        try
        {
            await _host.SyncEditorsAsync(_host.Lifetime);
            tests = await _workspace.GetTestsAsync(_host.Lifetime);
        }
        catch (Exception) when (_all.Count == 0)
        {
            Status = "The tests could not be read. Refresh to try again.";
            throw;
        }
        if (path == _host.WorkspacePath) Merge(tests);
    }

    /// <summary>Brings the list up to these tests. Rows that stay keep their results, and whether they are open.</summary>
    private void Merge(IReadOnlyList<TestMethodEntry> tests)
    {
        var declared = new HashSet<TestNode>();
        foreach (var test in tests)
        {
            var row = FindOrAdd(test.ProjectPath, new(test.ClassName, test.Method));
            row.Entry = test;
            declared.Add(row);
        }
        // One that no declaration was ever found for stays, because its result is all there is to know about it. Not so for a whole
        // project of them: that one is gone, or stood for the solution while the language service was not there.
        var projects = tests.Select(test => test.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _all.SelectMany(project => project.Methods()).Where(row => !declared.Contains(row) && (row.Entry is not null || !projects.Contains(row.ProjectPath))).ToArray()) Remove(gone);
        Sort();
        ReadTraitChoices();
        Publish();
        MarkProjectsAsync([.. projects]).Forget(fault => _host.ReportStatus(fault.Message));
    }

    private TestNode FindOrAdd(string projectPath, TestName test)
    {
        if (_byName.TryGetValue(test, out var rows) && rows.Find(row => row.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        var project = _all.Find(row => row.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase));
        if (project is null) _all.Add(project = new(TestNodeKind.Project, null, projectPath, default, Path.GetFileNameWithoutExtension(projectPath)));
        var type = project.All.Find(row => row.Test.ClassName == test.ClassName);
        if (type is null)
        {
            int dot = test.ClassName.LastIndexOf('.');
            project.All.Add(type = new(TestNodeKind.Class, project, projectPath, new(test.ClassName, ""), test.ClassName[(dot + 1)..].Replace('+', '.'), dot > 0 ? test.ClassName[..dot] : ""));
        }
        var row = new TestNode(TestNodeKind.Method, type, projectPath, test, test.Method);
        type.All.Add(row);
        if (rows is null) _byName[test] = [row]; else rows.Add(row);
        return row;
    }

    private void Remove(TestNode test)
    {
        if (_byName.TryGetValue(test.Test, out var rows) && rows.Remove(test) && rows.Count == 0) _byName.Remove(test.Test);
        test.Parent!.All.Remove(test);
        if (test.Parent.All.Count > 0) return;
        var project = test.Parent.Parent!;
        project.All.Remove(test.Parent);
        if (project.All.Count == 0) _all.Remove(project);
    }

    private void Sort()
    {
        _all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var project in _all)
        {
            project.All.Sort((a, b) => string.CompareOrdinal(a.Test.ClassName, b.Test.ClassName));
            // Tests are listed as they are written, which is the order they are thought about in.
            foreach (var type in project.All)
            {
                var written = type.All.OrderBy(test => test.Entry?.Path, StringComparer.OrdinalIgnoreCase).ThenBy(test => test.Entry?.Line).ToArray();
                type.All.Clear();
                type.All.AddRange(written);
            }
        }
    }

    /// <summary>Counts again from the tests up and shows the outcome.</summary>
    private void Publish()
    {
        var counts = default(TestCounts);
        foreach (var project in _all)
        {
            foreach (var type in project.All)
            {
                foreach (var test in type.All) test.Recount();
                type.Recount();
            }
            project.Recount();
            counts += project.Counts;
        }
        if (_playlistKeys is not null) counts = PlaylistCounts();
        Outcome = counts.Outcome;
        HasFailures = counts.Failed > 0;
        Status = counts.Total > 0 ? counts.ToString()
            : _host.WorkspacePath is null ? "Open a solution to see its tests."
            : !_workspace.IsConnected ? "The language service is not running, so the tests are not known. Run all still runs them."
            : "No tests yet. xUnit, NUnit and MSTest tests show up here when a project has some.";
        if (_playlist is not null) Status = PlaylistStatus(counts, Status);
        ApplyFilter();
        ShowDetails();
        _host.TestResultsChanged();
    }

    private void ApplyFilter()
    {
        var terms = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Shows(TestNode test) => ShowsByState(test) && ShowsByTrait(test) && ShowsByPlaylist(test)
            && terms.All(term => test.Test.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) || test.Parent!.Parent!.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || test.TraitText.Contains(term, StringComparison.OrdinalIgnoreCase));
        // Only the cases that failed, when that is all the list is narrowed to.
        bool failedCasesOnly = FailedOnly && !NotRunOnly && !SlowOnly;
        // Under a trait, an outcome or a duration a test is not under its class, so the class is named beside it.
        bool flat = GroupBy is TestGrouping.Trait or TestGrouping.Outcome or TestGrouping.Duration;
        foreach (var type in _all.SelectMany(project => project.All))
        {
            foreach (var test in type.All)
            {
                test.Context = flat ? type.Name : "";
                Show(test.Children, failedCasesOnly ? test.All.Where(Failed) : test.All);
            }
            Show(type.Children, type.All.Where(Shows));
        }
        foreach (var project in _all) Show(project.Children, project.All.Where(type => type.Children.Count > 0));
        Show(Projects, GroupBy == TestGrouping.Project ? _all.Where(project => project.Children.Count > 0) : Group());
    }

    private static void Show(BulkObservableCollection<TestNode> shown, IEnumerable<TestNode> rows)
    {
        var list = rows.ToArray();
        if (!shown.SequenceEqual(list)) shown.ReplaceAll(list);
    }

    private void ShowDetails()
    {
        var result = Selected is { Kind: TestNodeKind.Method or TestNodeKind.Case } row ? row.Result : null;
        Details = result is null ? null : new(result);
    }

    // ------------------------------------------------------------------ Running them

    private bool CanRun() => !IsHostBusy;
    private bool CanRunFailed() => !IsHostBusy && HasFailures;
    private bool CanRunAgain() => !IsHostBusy && _last is not null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAllAsync() => _playlist is null ? RunEverythingAsync() : RunPlaylistAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAsync(TestNode? row) => RunRowAsync(row ?? Selected, debug: false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task DebugAsync(TestNode? row) => RunRowAsync(row ?? Selected, debug: true);

    [RelayCommand(CanExecute = nameof(CanRunFailed))]
    private Task RunFailedAsync()
    {
        var failed = _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0 && InPlaylist(test)).Select(KeyOf).ToArray();
        return RunAsync(() => failed, debug: false, default);
    }

    [RelayCommand(CanExecute = nameof(CanRunAgain))]
    private Task RunAgainAsync() => _last is { } last ? RunAsync(() => last, debug: false, default) : Task.CompletedTask;

    public Task RunEverythingAsync(CancellationToken cancel = default) => RunAsync(() => Everything, debug: false, cancel);

    private Task RunRowAsync(TestNode? row, bool debug)
    {
        if (row is null)
        {
            _host.ReportStatus("Select a test, a class or a project first");
            return Task.CompletedTask;
        }
        if (row.Kind == TestNodeKind.Case) return RunCaseRowAsync(row, debug);
        var keys = KeysOf(row);
        return RunAsync(() => keys, debug, default);
    }

    /// <summary>Runs the test a lens is above, or the tests of the class it is above.</summary>
    public Task RunDeclaredAsync(string className, string? method, bool debug) => RunAsync(() => [new(null, className, method)], debug, default);

    /// <summary>Runs the test around <paramref name="line"/>, or every test in the file when the line is in none.</summary>
    public Task RunAtAsync(string path, int line, bool debug) => RunAsync(() =>
    {
        var inFile = _all.SelectMany(project => project.Methods()).Where(test => test.Entry is { } entry && entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var around = inFile.Where(test => test.Entry!.StartLine <= line && test.Entry.EndLine >= line).ToArray();
        return (around.Length > 0 ? around : inFile).Select(KeyOf).ToArray();
    }, debug, default);

    private static TestKey KeyOf(TestNode row) => row.Kind switch
    {
        TestNodeKind.Project => new(row.ProjectPath),
        TestNodeKind.Class => new(row.ProjectPath, row.Test.ClassName),
        _ => new(row.ProjectPath, row.Test.ClassName, row.Test.Method)
    };

    /// <param name="choose">Called once the list is up to date, so that a test written a moment ago is found.</param>
    private Task RunAsync(Func<IReadOnlyList<TestKey>> choose, bool debug, CancellationToken cancel) => RunAsync(_ => Task.FromResult<IReadOnlyList<TestKey>?>(choose()), debug, cancel);

    /// <param name="choose">Null when nothing is to run and the person has been told why.</param>
    /// <param name="settles">A run of these tests that ends well tests every change made before it, as a run of all of them does.</param>
    private async Task RunAsync(Func<CancellationToken, Task<IReadOnlyList<TestKey>?>> choose, bool debug, CancellationToken cancel, bool settles = false)
    {
        bool isReady = true;
        if (debug)
        {
            isReady = false;
            await _host.GuardAsync(async () => isReady = await _host.PrepareDebuggerAsync());
        }
        if (!isReady) return;
        // Before the build, which is of the configuration the setup chose.
        await EnsureRunSetupAsync();
        IReadOnlyList<TestTarget> plan = [];
        IReadOnlyDictionary<string, int>? changes = null;
        await _host.RunTestsAsync(async token =>
        {
            await ReadTestsAsync(token);
            if (await choose(token) is not { } keys) return [];
            plan = Plan(keys);
            if (plan.Count == 0)
            {
                _host.ReportStatus("There is no test here");
                return [];
            }
            // Taken after the documents were saved, so that what was saved for this run is tested by it.
            if (settles || ReferenceEquals(keys, Everything)) changes = SnapshotChanges();
            _last = keys;
            RunAgainCommand.NotifyCanExecuteChanged();
            _messenger.Send(new ShowToolMessage(Workbenches.Tests));
            // The whole solution is built at once when all of it is to run, and only what is needed otherwise.
            return plan.Count > 1 && plan.Count == _all.Count && _host.WorkspacePath is { } path && !path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)
                ? [path] : plan.Select(target => target.Path).ToArray();
        }, (configuration, token) => RunPlanAsync(plan, configuration, debug, token, changes), cancel, RunSetup.Applied.Configuration);
    }

    private IReadOnlyList<TestTarget> Plan(IReadOnlyList<TestKey> keys)
    {
        // Without a language service nothing is known about the tests, but they can all be run.
        if (_all.Count == 0) return ReferenceEquals(keys, Everything) && _host.WorkspacePath is { } workspace ? [new(workspace, null, [])] : [];
        var plan = new List<TestTarget>();
        foreach (var project in _all)
        {
            var tests = project.Methods().ToArray();
            var chosen = tests.Where(test => keys.Any(key => key.Covers(test))).ToArray();
            if (keys is [{ CaseFilter: { } filter }] && chosen.Length > 0) plan.Add(new(project.ProjectPath, filter, chosen, IsCase: true));
            else if (chosen.Length > 0) plan.Add(new(project.ProjectPath, chosen.Length == tests.Length ? null : FilterFor(keys, chosen), chosen));
        }
        return plan;
    }

    /// <param name="changes">The changes this run tests, which are forgotten when it ends well.</param>
    private async Task<string> RunPlanAsync(IReadOnlyList<TestTarget> plan, string configuration, bool debug, CancellationToken token, IReadOnlyDictionary<string, int>? changes = null)
    {
        var chosen = plan.SelectMany(target => target.Tests).ToArray();
        var silent = new List<string>();
        var broken = new List<string>();
        var ran = default(TestCounts);
        bool cancelled = false;
        IsRunning = true;
        foreach (var test in chosen) test.IsAwaited = true;
        Publish();
        try
        {
            foreach (var target in plan)
            {
                _host.ReportStatus($"Running the tests of {Path.GetFileNameWithoutExtension(target.Path)}…");
                var result = await RunTargetAsync(target, configuration, debug, token);
                foreach (var one in result.Results) ran += TestCounts.Of(one);
                if (result.Cancelled)
                {
                    cancelled = true;
                    break;
                }
                if (!result.HasResults) silent.Add(Path.GetFileNameWithoutExtension(target.Path));
                // Failed tests are a reason to end with an error. Without any, something else went wrong, such as a test that ended the whole process.
                else if (result.ExitCode != 0 && result.Results.All(one => one.Outcome != TestOutcome.Failed)) broken.Add(Path.GetFileNameWithoutExtension(target.Path));
            }
        }
        finally
        {
            IsRunning = false;
            foreach (var test in chosen) test.IsAwaited = false;
            Publish();
            // A save during the run was not looked at yet.
            RefreshIfShown();
        }
        if (cancelled) return "Test run cancelled";
        if (silent.Count == 0 && broken.Count == 0 && changes is not null) Settle(changes);
        if (silent.Count > 0) return $"{string.Join(", ", silent)} ended without results. Output says why.";
        if (broken.Count > 0) return $"{string.Join(", ", broken)} ended with an error, so results can be missing. Output says why.";
        return ran.Total == 0 ? "No test ran"
            : ran.Total == 1 ? "The test " + (ran.Failed > 0 ? "failed" : ran.Skipped > 0 ? "was skipped" : "passed")
            : ran.Failed > 0 ? $"{ran.Failed:N0} of {ran.Total:N0} tests failed"
            : (ran.Passed == 1 ? "1 test passed" : $"{ran.Passed:N0} tests passed") + (ran.Skipped > 0 ? $", {ran.Skipped:N0} skipped" : "");
    }

    private async Task<TestRunResult> RunTargetAsync(TestTarget target, string configuration, bool debug, CancellationToken token)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(token);
        var finished = new ConcurrentQueue<FinishedTest>();
        var heard = new HashSet<TestNode>();
        int posted = 0;
        bool hasEnded = false;
        Exception? notAttached = null;
        void ShowFinished()
        {
            Volatile.Write(ref posted, 0);
            bool any = false;
            while (finished.TryDequeue(out var test)) any |= Hear(target, test, heard);
            if (any && IsRunning) Publish();
        }
        // Thousands of quick tests finish in a second, and each time the whole list is counted.
        async Task ShowSoonAsync()
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), _time, run.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            _dispatcher.Post(ShowFinished);
        }
        async Task AttachAsync(WaitingTestHost waiting)
        {
            // This was posted, and the run can have ended since.
            if (hasEnded) return;
            try
            {
                if (waiting.IsNetFramework) throw new NotSupportedException("The bundled debugger supports .NET 5 and later only, and these tests run on .NET Framework. Run them without debugging.");
                await _host.AttachDebuggerAsync(waiting.ProcessId, run.Token);
            }
            // The host would wait for ever.
            catch (Exception exception)
            {
                if (!hasEnded && !run.IsCancellationRequested)
                {
                    notAttached = exception;
                    await run.CancelAsync();
                }
            }
        }
        TestRunResult result;
        using (var output = new BufferedBuildProgress(_dispatcher, batch => _host.AppendOutput(string.Join(Environment.NewLine, batch.Select(line => line.Text)))))
            result = await _build.RunTestsAsync(new(target.Path, configuration, target.Filter, debug, CoverageFor(), RunSetup.Applied), step =>
            {
                output.Report(new(step.Text, step.IsError));
                // A case's result waits for the results file, so that the other cases keep theirs.
                if (step.Finished is { } test && !target.IsCase)
                {
                    finished.Enqueue(test);
                    if (Interlocked.Exchange(ref posted, 1) == 0) ShowSoonAsync().Forget();
                }
                if (step.Waiting is { } waiting) _dispatcher.Post(() => AttachAsync(waiting).Forget());
            }, run.Token);
        hasEnded = true;
        ShowFinished();
        if (notAttached is not null) throw new InvalidOperationException("The test was not debugged. " + notAttached.Message, notAttached);
        Record(target, result);
        Collect(target, result);
        return result;
    }

    /// <summary>
    /// Takes a result from the run's output, which comes at once but says little. One whose title is not its name waits for the results file.
    /// </summary>
    private bool Hear(TestTarget target, FinishedTest finished, HashSet<TestNode> heard)
    {
        int arguments = finished.Title.IndexOf('(');
        var name = arguments < 0 ? finished.Title : finished.Title[..arguments];
        int dot = name.LastIndexOf('.');
        if (dot <= 0 || !_byName.TryGetValue(new(name[..dot], name[(dot + 1)..]), out var rows)) return false;
        if (rows.Find(row => row.ProjectPath.Equals(target.Path, StringComparison.OrdinalIgnoreCase)) is not { } test) return false;
        var result = new TestResult(test.Test.ClassName, test.Test.Method, arguments < 0 ? "" : finished.Title[arguments..], finished.Outcome, finished.Duration);
        // The first one ends what the last run said.
        var others = heard.Add(test) ? [] : test.Results;
        // A case heard twice ran for two frameworks, and the worse result counts.
        if (others.FirstOrDefault(other => other.Case == result.Case) is not { } same) test.Results = [.. others, result];
        else if (result.Outcome > same.Outcome) test.Results = [.. others.Where(other => other != same), result];
        test.IsAwaited = false;
        return true;
    }

    /// <summary>Takes what the results file says in place of what was heard. A cancelled run leaves the tests it did not get to as they were.</summary>
    private void Record(TestTarget target, TestRunResult run)
    {
        bool added = false;
        var recorded = new HashSet<TestNode>();
        foreach (var results in run.Results.GroupBy(result => new TestName(result.ClassName, result.Method)))
        {
            added |= !_byName.TryGetValue(results.Key, out var rows) || !rows.Exists(row => row.ProjectPath.Equals(target.Path, StringComparison.OrdinalIgnoreCase));
            var test = FindOrAdd(target.Path, results.Key);
            // One case that ran again takes the place of what it did before, beside the others.
            var kept = target.IsCase ? test.Results.Where(old => !results.Any(result => result.Case == old.Case)) : [];
            test.Results = kept.Concat(results).OrderBy(result => result.Case, StringComparer.Ordinal).ToArray();
            recorded.Add(test);
        }
        // Chosen, and not run after all: what it did before says nothing any more.
        if (run is { HasResults: true, Cancelled: false } && !target.IsCase)
            foreach (var test in target.Tests) if (!recorded.Contains(test)) test.Results = [];
        foreach (var test in target.Tests) test.IsAwaited = false;
        if (added) Sort();
        Publish();
    }

    // ------------------------------------------------------------------ Reading them

    /// <summary>What a test did when it last ran, for the lens above it. Without a method, that of its class.</summary>
    public TestOutcome OutcomeOf(string className, string? method)
    {
        if (method is not null) return _byName.TryGetValue(new(className, method), out var rows) ? rows.Max(row => row.Outcome) : TestOutcome.NotRun;
        return _all.SelectMany(project => project.All).Where(type => type.Test.ClassName == className).Select(type => type.Outcome).DefaultIfEmpty().Max();
    }

    /// <summary>Opens the test. A class opens on its first one.</summary>
    [RelayCommand]
    private Task OpenAsync(TestNode? row) => _host.GuardAsync(async () =>
    {
        var test = row is { Kind: TestNodeKind.Case } ? row.Parent : row is { Kind: TestNodeKind.Class } ? row.All.Find(child => child.Entry is not null) : row;
        // A double-click on a project opens its row, which the tree does by itself.
        if (test is not { Kind: TestNodeKind.Method }) return;
        if (test.Entry is not { } entry)
        {
            _host.ReportStatus($"The declaration of {test.Name} is not known");
            return;
        }
        await _host.NavigateAsync(entry.Path, entry.Line, entry.Column);
    });

    [RelayCommand]
    private Task OpenFrameAsync(TestFrame? frame) => frame is null ? Task.CompletedTask : _host.GuardAsync(() => _host.OpenFrameAsync(frame.Frame));

    [RelayCommand]
    private void ClearFilter()
    {
        Filter = "";
        FailedOnly = false;
        NotRunOnly = false;
        SlowOnly = false;
        SelectedTrait = AnyTrait;
    }

    // ------------------------------------------------------------------ Coverage

    /// <summary>What the test projects of one run with coverage wrote, in the order they ran.</summary>
    public sealed class CoverageCollection
    {
        public List<(string ProjectPath, TestCoverage Coverage)> Runs { get; } = [];
        /// <summary>Stopped before every project ran, so what was written is not the whole of it.</summary>
        public bool IsCancelled { get; internal set; }
    }

    // Set only while a run with coverage goes on; a plain run never sees it.
    private CoverageCollection? _coverage;

    /// <summary>Runs <paramref name="row"/>'s tests, or every test when there is no row, with coverage. Null when nothing ran.</summary>
    public Task<CoverageCollection?> RunWithCoverageAsync(TestNode? row) => CoveredAsync(row is null ? () => Everything : () => KeysOf(row));

    public Task<CoverageCollection?> RunFailedWithCoverageAsync()
    {
        var failed = _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0).Select(KeyOf).ToArray();
        if (failed.Length == 0)
        {
            _host.ReportStatus("No test failed when they last ran");
            return Task.FromResult<CoverageCollection?>(null);
        }
        return CoveredAsync(() => failed);
    }

    /// <summary>The test around <paramref name="line"/>, or every test in the file when the line is in none, with coverage.</summary>
    public Task<CoverageCollection?> RunAtWithCoverageAsync(string path, int line) => CoveredAsync(() =>
    {
        var inFile = _all.SelectMany(project => project.Methods()).Where(test => test.Entry is { } entry && entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var around = inFile.Where(test => test.Entry!.StartLine <= line && test.Entry.EndLine >= line).ToArray();
        return (around.Length > 0 ? around : inFile).Select(KeyOf).ToArray();
    });

    private async Task<CoverageCollection?> CoveredAsync(Func<IReadOnlyList<TestKey>> choose)
    {
        // A run that is already going on would take the request as its own.
        if (IsHostBusy || IsRunning)
        {
            _host.ReportStatus("Wait for the current workspace operation to finish");
            return null;
        }
        var collection = new CoverageCollection();
        _coverage = collection;
        try
        {
            await RunAsync(choose, debug: false, default);
        }
        finally
        {
            if (ReferenceEquals(_coverage, collection)) _coverage = null;
        }
        return collection.Runs.Count == 0 ? null : collection;
    }

    private CoverageOptions? CoverageFor() => _coverage is null ? null : new();

    private void Collect(TestTarget target, TestRunResult result)
    {
        if (_coverage is not { } collection) return;
        collection.IsCancelled |= result.Cancelled;
        if (result.Coverage is { } coverage) collection.Runs.Add((target.Path, coverage));
    }

    // ------------------------------------------------------------------ Agents

    /// <summary>How a run an agent asked for went: whether any test was run, and the tests it chose.</summary>
    public sealed record AgentRun(bool Ran, IReadOnlyList<StudioTest> Tests);

    /// <summary>Every test of the solution with what it did when it last ran, whatever the pane's filter shows. Reads the list anew when sources changed.</summary>
    public async Task<IReadOnlyList<StudioTest>> TestsForAgentAsync(CancellationToken cancel)
    {
        if (_host.WorkspacePath is not null && _workspace.IsConnected && !IsRunning) await ReadTestsAsync(cancel);
        return [.. _all.SelectMany(project => project.Methods()).Select(ForAgent)];
    }

    /// <summary>
    /// Saves, builds and runs the chosen tests as the pane's Run does, under the workspace gate, and returns once the run ended.
    /// Ran is false when nothing ran: the build failed, the run was cancelled, or the workspace was busy.
    /// </summary>
    public async Task<AgentRun> RunForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, CancellationToken cancel)
    {
        bool ran = false;
        IReadOnlyList<TestTarget> plan = [];
        await EnsureRunSetupAsync();
        await _host.RunTestsAsync(async token =>
        {
            await ReadTestsAsync(token);
            var keys = choices.Select(choice => new TestKey(choice.ProjectPath, choice.ClassName, choice.Method)).ToArray();
            IReadOnlyList<TestKey> chosen = !failedOnly ? keys
                : [.. _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0 && keys.Any(key => key.Covers(test))).Select(KeyOf)];
            // Every test, when the language service does not know them: the plan stands for the whole solution then.
            plan = Plan(chosen.Count == 1 && chosen[0] == new TestKey() ? Everything : chosen);
            if (plan.Count == 0)
            {
                _host.ReportStatus("There is no test here");
                return [];
            }
            _last = chosen;
            RunAgainCommand.NotifyCanExecuteChanged();
            _messenger.Send(new ShowToolMessage(Workbenches.Tests));
            return plan.Count > 1 && plan.Count == _all.Count && _host.WorkspacePath is { } path && !path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)
                ? [path] : plan.Select(target => target.Path).ToArray();
        },
        (configuration, token) =>
        {
            ran = true;
            return RunPlanAsync(plan, configuration, debug: false, token);
        },
        cancel,
        RunSetup.Applied.Configuration);
        var tests = plan.SelectMany(target => target.Tests).Distinct().Select(ForAgent).ToArray();
        // A run of the whole solution without a known list has its results recorded as they came.
        if (ran && tests.Length == 0) tests = [.. _all.SelectMany(project => project.Methods()).Where(test => test.Results.Count > 0).Select(ForAgent)];
        return new(ran, tests);
    }

    /// <summary>
    /// Runs the chosen tests with coverage, or every test for a single empty choice, and returns what the test projects wrote; null when
    /// nothing ran. Unlike the pane's commands it can be cancelled, since an agent's call can be.
    /// </summary>
    public async Task<CoverageCollection?> RunWithCoverageForAgentAsync(IReadOnlyList<StudioTestChoice> choices, CancellationToken cancel)
    {
        if (IsHostBusy || IsRunning) throw new InvalidOperationException("A build, test run or launch is going on. Wait for it to end, then try again.");
        var keys = choices.Select(choice => new TestKey(choice.ProjectPath, choice.ClassName, choice.Method)).ToArray();
        // The plan for every test is recognized by reference: it stands for the whole solution even when the tests are not known.
        IReadOnlyList<TestKey> chosen = keys.Length == 1 && keys[0] == new TestKey() ? Everything : keys;
        var collection = new CoverageCollection();
        _coverage = collection;
        try
        {
            await RunAsync(() => chosen, debug: false, cancel);
        }
        finally
        {
            if (ReferenceEquals(_coverage, collection)) _coverage = null;
        }
        return collection.Runs.Count == 0 ? null : collection;
    }

    /// <summary>
    /// The tests the changes since <paramref name="baseline"/> can affect, or since the pane's chosen baseline when it is null. The files in
    /// <paramref name="unsaved"/> (open with edits not on disk) count as changed too, since the language service already sees their text.
    /// </summary>
    public async Task<StudioAffectedTests> AffectedForAgentAsync(StudioAffectedBaseline? baseline, IReadOnlyList<string> unsaved, CancellationToken cancel)
    {
        var chosen = baseline ?? (Baseline == AffectedTestsBaseline.LastCommit ? StudioAffectedBaseline.LastCommit : StudioAffectedBaseline.LastTestRun);
        if (!_workspace.IsConnected)
            throw new InvalidOperationException("The language service is not running, so the affected tests are not known. It starts once the solution has loaded: try again in a moment, or run all tests with tests_run.");
        // Editors pass their text to the language service after a pause in typing; hand it over now, so that a test or a use typed a moment
        // ago is part of the answer, as the pane's own run has it through ReadTestsAsync.
        await _host.SyncEditorsAsync(cancel);
        var paths = new HashSet<string>(unsaved, StringComparer.OrdinalIgnoreCase);
        if (chosen == StudioAffectedBaseline.LastTestRun) paths.UnionWith(_changes.Keys);
        // As the pane does: until a run has tested the changes in this session, Git's changes stand in for the saves before it.
        bool fromGit = chosen == StudioAffectedBaseline.LastCommit || !_hasTestedChanges;
        var committed = fromGit && _host is IAffectedTestsHost host ? await host.GetChangesSinceCommitAsync(cancel) : null;
        if (committed is not null) paths.UnionWith(committed);
        if (paths.Count == 0)
            return new(chosen, [], [], 0, true, chosen == StudioAffectedBaseline.LastCommit
                ? committed is null ? "There is no last commit to compare with: the workspace is not in a Git repository, or Git is not installed. Ask with since set to last_test_run."
                    : "Nothing changed since the last commit, so no test is affected."
                : _hasTestedChanges ? "Nothing changed since the tests last ran, so no test is affected."
                : "No change is known yet. Run all tests once; from then on the files saved since are the changes.");
        var result = await _workspace.GetAffectedTestsAsync(new([.. paths]), cancel);
        string? status = result.Status ?? (result.ChangedFiles == 0 ? $"None of the {paths.Count:N0} changed files belongs to a loaded project." : null);
        return new(chosen, [.. result.Tests.Select(test => new StudioTestChoice(test.ProjectPath, test.ClassName, test.Method))], [.. paths], result.Projects, result.IsNarrowed, status);
    }

    /// <summary>The traits of every test the pane knows, as it shows them ("Category: Slow"), by <see cref="TraitKey"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TraitsForAgent()
    {
        var traits = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var test in _all.SelectMany(project => project.Methods()))
            if (test.Entry?.Traits is { Count: > 0 } found) traits[TraitKey(test.ProjectPath, test.Test.ClassName, test.Test.Method)] = [.. found.Select(trait => trait.ToString()).Distinct(StringComparer.Ordinal)];
        return traits;
    }

    public static string TraitKey(string projectPath, string className, string method) => projectPath + "\n" + className + "\n" + method;

    private static StudioTest ForAgent(TestNode test) => new(test.ProjectPath, test.Test.ClassName, test.Test.Method, test.Entry?.Path, test.Entry?.Line, AgentOutcome(test.Outcome),
        [.. test.Results.Select(result => new StudioTestResult(result.Case, AgentOutcome(result.Outcome), result.Duration, result.Message, result.StackTrace, result.Output))]);

    private static StudioTestOutcome AgentOutcome(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Running => StudioTestOutcome.Running, TestOutcome.Passed => StudioTestOutcome.Passed, TestOutcome.Skipped => StudioTestOutcome.Skipped,
        TestOutcome.Failed => StudioTestOutcome.Failed, _ => StudioTestOutcome.NotRun,
    };
}

using WpfStudio.App.Features.DebugThreads;
using WpfStudio.Core.Debugging.DebugThreads;

namespace WpfStudio.Shell.Tests;

/// <summary>Debug > Threads and stacks over a fake debugger: reading, the two tabs, grouping, switching threads, and what shows while the program runs.</summary>
public sealed class DebugThreadsViewModelTests
{
    private const string Root = @"C:\src\Shop";

    [Fact]
    public async Task OpeningWhileTheProgramRunsOnlySetsTheStatus()
    {
        var (model, source, host, _) = Create(Deadlock());
        source.IsStopped = false;
        await model.OpenAsync();
        Assert.False(model.IsOpen);
        Assert.Equal(["Pause the program to see its threads"], host.Statuses);
        Assert.Equal(0, source.Reads);
        Assert.Equal(0, host.OpenChanges);
    }

    [Fact]
    public async Task TheShellCommandWhileNothingIsDebuggedOnlySetsTheStatus()
    {
        await using var test = new ShellTestContext();
        await test.Shell.ShowDebugThreadsCommand.ExecuteAsync(null);
        Assert.False(test.Shell.DebugThreads.IsOpen);
        Assert.Equal(DebugThreadsViewModel.NotStoppedStatus, test.Shell.Status);
    }

    [Fact]
    public async Task OpeningReadsEveryThreadWithProgressAndFillsBothTabs()
    {
        var (model, source, host, _) = Create(Deadlock());
        var progress = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DebugThreadsViewModel.ProgressText)) progress.Add(model.ProgressText);
        };
        await model.OpenAsync();

        Assert.True(model.IsOpen);
        Assert.Equal(1, host.OpenChanges);
        Assert.Equal((DebugThreadsViewModel.MaxThreads, DebugThreadsViewModel.MaxFrames), source.Limits);
        Assert.Equal(["Reading threads…", "Reading 1 of 4 threads", "Reading 2 of 4 threads", "Reading 3 of 4 threads", "Reading 4 of 4 threads"], progress);
        Assert.Equal(DebugThreadsPhase.Ready, model.Phase);
        Assert.True(model.HasLists);
        Assert.Equal("4 threads", model.CountText);
        Assert.Equal([1, 7, 8, 9], model.Rows.Select(row => row.Id));
        Assert.Equal(["UI thread", "Pool worker", "Pool worker", "Pool worker"], model.Rows.Select(row => row.Kind));
        Assert.Equal("waiting for the UI thread", model.Rows[1].Doing);
        Assert.Equal("Dispatcher.Invoke", model.Rows[1].DecidedBy);
        Assert.Equal("OrdersService.Report · OrdersService.cs:77", model.Rows[1].TopFrame);
        // The current thread is marked and selected, and its stack shows beside the list.
        Assert.Equal([true, false, false, false], model.Rows.Select(row => row.IsCurrent));
        Assert.Equal(1, model.SelectedRow?.Id);
        Assert.Equal(model.Rows[0].Info.Thread.Frames.Count, model.SelectedRow!.Frames.Count);
        // The Stacks tab: the UI thread alone, and the three pool threads sharing the pool's frames.
        Assert.Equal(["3 threads", "Main Thread"], model.Nodes.Select(node => node.Title).OrderBy(title => title, StringComparer.Ordinal));
        Assert.Contains(model.Nodes, node => node.IsCurrentPath && node.Title == "Main Thread");
    }

    [Fact]
    public async Task TheSummaryNamesAPossibleDeadlockAndIsEmptyWithoutOne()
    {
        var (model, source, _, _) = Create(Deadlock());
        await model.OpenAsync();
        Assert.Equal("The UI thread is blocked waiting for a task (in `OrdersViewModel.Load`) while 2 threads wait for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on.", model.Summary);

        source.Snapshot = new(1, [Ui(1, idle: true), WaitsForUi(7)], 2);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("", model.Summary);
    }

    [Fact]
    public async Task GroupingAndTheFilterShapeTheThreadsList()
    {
        var (model, _, _, _) = Create(Deadlock());
        await model.OpenAsync();

        model.GroupBy = DebugThreadsGroupBy.Activity;
        Assert.Equal(["Waiting for the UI thread · 2 threads", "Waiting for the UI thread · 2 threads", "Waiting for a task: synchronous wait on asynchronous code · 1 thread", "Idle pool worker · 1 thread"],
            model.Rows.Select(row => row.GroupTitle));
        Assert.Equal([7, 8, 1, 9], model.Rows.Select(row => row.Id));

        model.GroupBy = DebugThreadsGroupBy.None;
        Assert.All(model.Rows, row => Assert.Equal("", row.GroupTitle));

        model.Filter = "OrdersService";
        Assert.Equal([7, 8], model.Rows.Select(row => row.Id));
        model.Filter = "nothing like this";
        Assert.Empty(model.Rows);
        Assert.True(model.IsEmpty);
        model.Filter = "";

        model.HideForeign = true;
        Assert.Equal([1, 7, 8], model.Rows.Select(row => row.Id)); // The idle pool thread has no code of the solution.
    }

    [Fact]
    public async Task EnterMakesTheThreadCurrentAndGoesToItsTopFrameWithSource()
    {
        var (model, source, host, _) = Create(Deadlock());
        await model.OpenAsync();
        var row = model.Rows.Single(candidate => candidate.Id == 7);

        await model.SwitchToThreadCommand.ExecuteAsync(row);

        // Frame 6 is OrdersService.Report, the first frame with source under the six of Dispatcher.Invoke.
        Assert.Equal([(7, 6)], source.Selected);
        Assert.Equal([false, true, false, false], model.Rows.Select(candidate => candidate.IsCurrent));
        Assert.Contains(model.Nodes, node => node.IsCurrentPath && node.Title == "3 threads");
        Assert.False(model.IsOpen); // The editor behind shows the frame.
        Assert.Equal(".NET TP Worker · OrdersService.Report · OrdersService.cs:77", host.Statuses[^1]);
        Assert.Equal([(Root + @"\OrdersService.cs", 77)], host.Shown); // Once: the debugger shows it as its selection changes.
    }

    [Fact]
    public async Task GoingToTheFrameTheDebuggerAlreadySelectedShowsItsSourceAgain()
    {
        var (model, _, host, _) = Create(Deadlock());
        await model.OpenAsync();
        await model.GoToFrameCommand.ExecuteAsync(model.SelectedRow!.Frames[4]);
        Assert.Equal([(Root + @"\OrdersViewModel.cs", 42)], host.Shown);

        // Another document was opened since; the same frame is chosen again, and the debugger's selection does not change.
        await model.OpenAsync();
        await model.GoToFrameCommand.ExecuteAsync(model.SelectedRow!.Frames[4]);
        Assert.Equal([(Root + @"\OrdersViewModel.cs", 42), (Root + @"\OrdersViewModel.cs", 42)], host.Shown);
        Assert.False(model.IsOpen);

        // Enter on the current thread goes to its top frame with source, which is the one selected.
        await model.OpenAsync();
        await model.SwitchToThreadCommand.ExecuteAsync(model.Rows.Single(row => row.Id == 1));
        Assert.Equal(3, host.Shown.Count);
        Assert.Equal((Root + @"\OrdersViewModel.cs", 42), host.Shown[^1]);
    }

    [Fact]
    public async Task AThreadWithoutSourceBecomesCurrentAndTheViewStaysOpen()
    {
        var (model, source, host, _) = Create(Deadlock());
        await model.OpenAsync();
        await model.SwitchToThreadCommand.ExecuteAsync(model.Rows.Single(row => row.Id == 9));
        Assert.Equal([(9, 0)], source.Selected);
        Assert.True(model.IsOpen);
        Assert.Equal(".NET TP Worker is the current thread. Its frame has no source to show.", host.Statuses[^1]);
    }

    [Fact]
    public async Task AFrameOfTheStackOrOfTheMergedStacksGoesThere()
    {
        var (model, source, _, _) = Create(Deadlock());
        await model.OpenAsync();
        await model.GoToFrameCommand.ExecuteAsync(model.SelectedRow!.Frames[7]);
        Assert.Equal((1, 7), source.Selected[^1]);

        await model.OpenAsync();
        var pool = model.Nodes.Single(node => node.Title == "3 threads");
        var report = Flatten(pool).SelectMany(node => node.Lines).First(line => line.HasSource && line.Text.StartsWith("Shop.OrdersService.Report", StringComparison.Ordinal));
        await model.GoToStackFrameCommand.ExecuteAsync(report);
        Assert.Equal((7, 6), source.Selected[^1]); // The first of the threads that run there, as the current thread does not.
    }

    [Fact]
    public async Task RuntimeFramesFoldUnlessShown()
    {
        var (model, _, _, _) = Create(Deadlock());
        await model.OpenAsync();
        var pool = model.Nodes.Single(node => node.Title == "3 threads");
        Assert.Equal("… 2 runtime frames", pool.Lines[0].Text); // The pool's loop that all three share.
        model.ShowRuntimeFrames = true;
        pool = model.Nodes.Single(node => node.Title == "3 threads");
        Assert.DoesNotContain(pool.Lines, line => line.IsFolded);
    }

    [Fact]
    public async Task RunningReplacesTheListsAndTheNextStopReadsAgain()
    {
        var (model, source, _, _) = Create(Deadlock());
        await model.OpenAsync();

        source.IsStopped = false;
        source.Raise();
        Assert.Equal(DebugThreadsPhase.Running, model.Phase);
        Assert.False(model.HasLists);
        Assert.Empty(model.Rows);
        Assert.Empty(model.Nodes);
        Assert.Equal("", model.Summary);
        Assert.Equal("Running. Pause the program to see its threads again.", model.Message);

        source.IsStopped = true;
        source.Snapshot = new(7, [Ui(1, idle: true), WaitsForUi(7)], 2);
        source.Raise();
        await source.LastRead!;
        Assert.Equal(2, source.Reads);
        Assert.Equal(DebugThreadsPhase.Ready, model.Phase);
        Assert.Equal([1, 7], model.Rows.Select(row => row.Id));
        Assert.True(model.Rows[1].IsCurrent);
    }

    [Fact]
    public async Task TheEndOfTheSessionSaysSo()
    {
        var (model, source, _, _) = Create(Deadlock());
        await model.OpenAsync();
        source.IsStopped = false;
        source.IsActive = false;
        source.Raise();
        Assert.Equal(DebugThreadsPhase.Ended, model.Phase);
        Assert.Equal("The debugging session ended.", model.Message);
    }

    [Fact]
    public async Task ReopeningWithoutANewStopKeepsTheReadAndAStopWhileClosedReadsAgain()
    {
        var (model, source, _, _) = Create(Deadlock());
        await model.OpenAsync();
        model.CloseCommand.Execute(null);
        Assert.False(model.IsOpen);
        await model.OpenAsync();
        Assert.Equal(1, source.Reads);

        model.CloseCommand.Execute(null);
        source.Raise(); // A new stop while closed: nothing is read until the view opens.
        Assert.Equal(1, source.Reads);
        await model.OpenAsync();
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task AReadCanBeStoppedAndAFailedReadSaysWhatToDo()
    {
        var (model, source, _, _) = Create(Deadlock());
        source.Gate = new TaskCompletionSource();
        var opening = model.OpenAsync();
        Assert.True(model.IsReading);
        model.StopReadingCommand.Execute(null);
        await opening;
        Assert.Equal(DebugThreadsPhase.Failed, model.Phase);
        Assert.Equal("Reading stopped. Choose Refresh to read the threads again.", model.Message);

        source.Gate = null;
        source.Failure = new InvalidOperationException("The adapter did not answer.");
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("The threads could not be read: The adapter did not answer. Choose Refresh to try again.", model.Message);

        source.Failure = null;
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(DebugThreadsPhase.Ready, model.Phase);
    }

    [Fact]
    public async Task ManyThreadsSayHowManyWereRead()
    {
        var (model, source, _, _) = Create(Deadlock());
        source.Snapshot = source.Snapshot with { TotalThreads = 340 };
        await model.OpenAsync();
        Assert.Equal("Showing the first 4 of 340 threads", model.CountText);
    }

    [Fact]
    public async Task CopyAllStacksPutsTheReportOnTheClipboard()
    {
        var (model, _, host, desktop) = Create(Deadlock());
        await model.OpenAsync();
        model.Filter = "OrdersService"; // Copies every thread, not only those shown.
        model.CopyAllStacksCommand.Execute(null);
        var text = Assert.Single(desktop.Copied).ReplaceLineEndings("\n");
        Assert.StartsWith("4 threads\nThe UI thread is blocked waiting for a task", text, StringComparison.Ordinal);
        Assert.Contains("for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nThread 1 \"Main Thread\" · UI thread · waiting for a task: synchronous wait on asynchronous code (Task.get_Result) · current\n", text, StringComparison.Ordinal);
        Assert.Equal("Copied the stacks of 4 threads", host.Statuses[^1]);

        desktop.ClipboardBusy = true;
        model.CopyAllStacksCommand.Execute(null);
        Assert.Equal("The clipboard is in use by another program. Try again.", host.Statuses[^1]);
    }

    // ------------------------------------------------------------------ Fakes and stacks

    private static (DebugThreadsViewModel Model, FakeSource Source, FakeHost Host, FakeDesktop Desktop) Create(DebugThreadsSnapshot snapshot)
    {
        var host = new FakeHost();
        var source = new FakeSource { Snapshot = snapshot, Host = host };
        var desktop = new FakeDesktop();
        return (new DebugThreadsViewModel(host, source, desktop), source, host, desktop);
    }

    private static IEnumerable<DebugThreadsNodeRow> Flatten(DebugThreadsNodeRow node) => node.Children.SelectMany(Flatten).Prepend(node);

    private static DebugThreadsSnapshot Deadlock() => new(1, [Ui(1, idle: false), WaitsForUi(7), WaitsForUi(8), IdlePool(9)], 4);

    private static DebugThreadsFrame F(string name) => new(name);
    private static DebugThreadsFrame Src(string name, string file, int line) => new(name, Root + @"\" + file, line);

    private static readonly DebugThreadsFrame[] MessageLoop =
    [
        F("System.Windows.Threading.Dispatcher.PushFrameImpl(System.Windows.Threading.DispatcherFrame frame)"), F("System.Windows.Threading.Dispatcher.PushFrame(System.Windows.Threading.DispatcherFrame frame)"),
        F("System.Windows.Threading.Dispatcher.Run()"), F("System.Windows.Application.RunDispatcher(object ignore)"), F("System.Windows.Application.Run()"), Src("Shop.App.Main()", @"obj\App.g.cs", 51),
    ];

    private static readonly DebugThreadsFrame[] PoolLoop =
    [
        F("System.Threading.ExecutionContext.RunFromThreadPoolDispatchLoop(System.Threading.Thread threadPoolThread, System.Threading.ExecutionContext executionContext, System.Threading.ContextCallback callback, object state)"),
        F("System.Threading.ThreadPoolWorkQueue.Dispatch()"), F("System.Threading.PortableThreadPool.WorkerThread.WorkerDoWork(System.Threading.PortableThreadPool threadPoolInstance, ref bool spinWait)"),
        F("System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart()"),
    ];

    private static DebugThreadsThread Ui(int id, bool idle) => new(id, "Main Thread", idle
        ? [F("MS.Win32.UnsafeNativeMethods.GetMessageW(ref System.Windows.Interop.MSG msg, System.Runtime.InteropServices.HandleRef hWnd, int uMsgFilterMin, int uMsgFilterMax)"), .. MessageLoop]
        : [F("System.Threading.Monitor.Wait(object obj, int millisecondsTimeout)"), F("System.Threading.ManualResetEventSlim.Wait(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"),
           F("System.Threading.Tasks.Task.InternalWaitCore(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"), F("System.Threading.Tasks.Task<System.__Canon>.get_Result()"),
           Src("Shop.OrdersViewModel.Load()", "OrdersViewModel.cs", 42), Src("Shop.MainWindow.OnLoadClick(object sender, System.Windows.RoutedEventArgs e)", "MainWindow.xaml.cs", 18), .. MessageLoop]);

    private static DebugThreadsThread WaitsForUi(int id) => new(id, ".NET TP Worker",
    [
        F("System.Threading.WaitHandle.WaitOneNoCheck(int millisecondsTimeout, bool useTrueTimeout)"), F("System.Threading.WaitHandle.WaitOne(int millisecondsTimeout)"),
        F("System.Windows.Threading.DispatcherOperation.DispatcherOperationEvent.WaitOne()"), F("System.Windows.Threading.DispatcherOperation.Wait(System.TimeSpan timeout)"),
        F("System.Windows.Threading.Dispatcher.InvokeImpl(System.Windows.Threading.DispatcherOperation operation, System.Threading.CancellationToken cancellationToken, System.TimeSpan timeout)"),
        F("System.Windows.Threading.Dispatcher.Invoke(System.Action callback)"), Src("Shop.OrdersService.Report(int count)", "OrdersService.cs", 77), .. PoolLoop,
    ]);

    private static DebugThreadsThread IdlePool(int id) => new(id, ".NET TP Worker",
        [F("System.Threading.LowLevelLifoSemaphore.WaitForSignal(int timeoutMs)"), F("System.Threading.LowLevelLifoSemaphore.Wait(int timeoutMs, bool spinWait)"), .. PoolLoop.Skip(2)]);

    private sealed class FakeHost : IDebugThreadsHost
    {
        public List<string> Statuses { get; } = [];
        public int OpenChanges { get; private set; }
        public string? SolutionDirectory => Root;
        public void ShowStatus(string status) => Statuses.Add(status);
        public void DebugThreadsOpenChanged() => OpenChanges++;
        /// <summary>Where the editor was sent, by the debugger (see <see cref="FakeSource"/>) or by the view.</summary>
        public List<(string Path, int Line)> Shown { get; } = [];

        public Task ShowSourceAsync(string path, int line)
        {
            Shown.Add((path, line));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSource : IDebugThreadsSource
    {
        public bool IsActive { get; set; } = true;
        public bool IsStopped { get; set; } = true;
        public event Action? StateChanged;
        public required DebugThreadsSnapshot Snapshot { get; set; }
        public int Reads { get; private set; }
        public (int Threads, int Frames) Limits { get; private set; }
        public TaskCompletionSource? Gate { get; set; }
        public Exception? Failure { get; set; }
        public Task? LastRead { get; private set; }
        public List<(int ThreadId, int FrameIndex)> Selected { get; } = [];
        public void Raise() => StateChanged?.Invoke();

        public Task<DebugThreadsSnapshot> ReadAsync(int maxThreads, int maxFrames, Action<int, int> progress, CancellationToken cancellationToken)
        {
            var read = ReadCoreAsync(maxThreads, maxFrames, progress, cancellationToken);
            LastRead = read;
            return read;
        }

        private async Task<DebugThreadsSnapshot> ReadCoreAsync(int maxThreads, int maxFrames, Action<int, int> progress, CancellationToken cancellationToken)
        {
            Reads++;
            Limits = (maxThreads, maxFrames);
            if (Failure is { } failure) throw failure;
            for (var index = 1; index <= Snapshot.Threads.Count; index++) progress(index, Snapshot.Threads.Count);
            if (Gate is { } gate) await gate.Task.WaitAsync(cancellationToken);
            return Snapshot;
        }

        public required FakeHost Host { get; init; }
        /// <summary>The debugger's selection: at a stop, the first frame of the current thread.</summary>
        private (int ThreadId, int FrameIndex)? selection;

        /// <summary>As the debugger does, shows a frame's source only when its selection changes to that frame.</summary>
        public Task<bool> SelectFrameAsync(int threadId, int frameIndex, CancellationToken cancellationToken)
        {
            Selected.Add((threadId, frameIndex));
            var current = selection ?? (Snapshot.CurrentThreadId, 0);
            var changed = false;
            if (current.ThreadId != threadId)
            {
                current = (threadId, 0);
                Show(current);
                changed = true;
            }
            if (frameIndex >= 0 && current.FrameIndex != frameIndex)
            {
                current = (threadId, frameIndex);
                Show(current);
                changed = true;
            }
            selection = current;
            return Task.FromResult(changed);
        }

        private void Show((int ThreadId, int FrameIndex) at)
        {
            var frames = Snapshot.Threads.First(thread => thread.Id == at.ThreadId).Frames;
            if (at.FrameIndex < frames.Count && frames[at.FrameIndex] is { HasSource: true } frame) _ = Host.ShowSourceAsync(frame.Path!, frame.Line);
        }
    }
}

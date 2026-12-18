using WpfStudio.Core.Debugging.DebugThreads;
using static WpfStudio.Core.Tests.DebugThreads.DebugThreadsStacks;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>What a thread is doing, decided from the top of its stack: each rule with a stack it fits and a near miss it must not.</summary>
public sealed class DebugThreadsRulesTests
{
    private static DebugThreadsWaitHint Decide(params IEnumerable<DebugThreadsFrame>[] parts) => DebugThreadsRules.Decide(Stack(parts));
    private static string Deciding(DebugThreadsFrame[] frames) => frames[DebugThreadsRules.Decide(frames).FrameIndex].ShortName;

    [Fact]
    public void AnIdleUiThreadWaitsForMessagesAndIsNotBlocked()
    {
        var hint = DebugThreadsRules.Decide(IdleUiThread().Frames);
        Assert.Equal(DebugThreadsActivity.WaitingForMessages, hint.Activity);
        Assert.False(hint.IsBlocked);
        Assert.Equal("Dispatcher.PushFrameImpl", IdleUiThread().Frames[hint.FrameIndex].ShortName);
        Assert.Equal("waiting for messages", hint.Text);
    }

    [Fact]
    public void AnIdleUiThreadWithoutNativeFramesStillWaitsForMessages() =>
        Assert.Equal(DebugThreadsActivity.WaitingForMessages, Decide(GetMessage.Skip(1), MessageLoop).Activity);

    [Fact]
    public void AUiThreadWithItsLoopOnTopWaitsForMessages() => Assert.Equal(DebugThreadsActivity.WaitingForMessages, Decide(MessageLoop).Activity);

    [Fact]
    public void AUiThreadDoingLayoutInsideItsLoopIsRunningNotIdle()
    {
        var hint = Decide([F("System.Windows.FrameworkElement.MeasureCore(System.Windows.Size availableSize)"), F("System.Windows.ContextLayoutManager.UpdateLayout()"),
            F("System.Windows.Threading.DispatcherOperation.InvokeImpl()")], MessageLoop);
        Assert.Equal(DebugThreadsActivity.Running, hint.Activity);
    }

    [Fact]
    public void AUiThreadInAHandlerWithItsLoopBelowIsRunning() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([Src("Shop.MainWindow.OnLoadClick()", "MainWindow.xaml.cs", 18)], ClickRouting, MessageLoop).Activity);

    [Fact]
    public void AModalDialogsNestedLoopIsWaitingForMessages() =>
        Assert.Equal(DebugThreadsActivity.WaitingForMessages, Decide(GetMessage, [F("System.Windows.Threading.Dispatcher.PushFrameImpl(System.Windows.Threading.DispatcherFrame frame)"),
            F("System.Windows.Window.ShowHelper(object booleanBox)"), F("System.Windows.Window.ShowDialog()"), Src("Shop.MainWindow.OnEdit()", "MainWindow.xaml.cs", 30)], ClickRouting, MessageLoop).Activity);

    [Fact]
    public void TaskResultOnTheUiThreadIsASynchronousWaitOnAsynchronousCode()
    {
        var thread = UiBlockedOnTask();
        var hint = DebugThreadsRules.Decide(thread.Frames);
        Assert.Equal(DebugThreadsActivity.WaitingForTask, hint.Activity);
        Assert.Equal("waiting for a task: synchronous wait on asynchronous code", hint.Text);
        Assert.Equal("Task.get_Result", thread.Frames[hint.FrameIndex].ShortName);
        Assert.Equal("OrdersViewModel.Load", thread.Frames[hint.CallerIndex].ShortName);
        Assert.True(hint.IsBlocked);
    }

    [Fact]
    public void TaskWaitDecidesOverTheEventItWaitsOn()
    {
        DebugThreadsFrame[] frames = [.. TaskResultWait.Take(4), F("System.Threading.Tasks.Task.Wait()"), Src("Shop.Startup.Run()", "Startup.cs", 9)];
        Assert.Equal(DebugThreadsActivity.WaitingForTask, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("Task.Wait", Deciding(frames));
    }

    [Fact]
    public void GetAwaiterGetResultThatBlocksIsAWaitForATask()
    {
        DebugThreadsFrame[] frames = [.. TaskResultWait.Take(4), F("System.Threading.Tasks.Task.InternalWait(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"),
            F("System.Runtime.CompilerServices.TaskAwaiter.HandleNonSuccessAndDebuggerNotification(System.Threading.Tasks.Task task, System.Threading.Tasks.ConfigureAwaitOptions options)"),
            F("System.Runtime.CompilerServices.TaskAwaiter<int>.GetResult()"), Src("Shop.Startup.Run()", "Startup.cs", 9)];
        Assert.Equal(DebugThreadsActivity.WaitingForTask, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("TaskAwaiter.GetResult", Deciding(frames));
    }

    [Fact]
    public void GetResultOnTopWithoutAWaitAboveItIsRunning() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Runtime.CompilerServices.TaskAwaiter.GetResult()"), Src("Shop.Startup.<RunAsync>d__2.MoveNext()", "Startup.cs", 14)], PoolWorkItem).Activity);

    [Fact]
    public void APoolThreadRunningUserCodeAboveTaskFramesIsRunning()
    {
        var hint = Decide([Src("Shop.Report.Compute(int month)", "Report.cs", 55), Src("Shop.Report.<>c.<Build>b__3_0()", "Report.cs", 20)], PoolWorkItem);
        Assert.Equal(DebugThreadsActivity.Running, hint.Activity);
        Assert.Equal(-1, hint.FrameIndex);
        Assert.False(hint.IsBlocked);
    }

    [Fact]
    public void APoolThreadRunningLibraryCodeIsRunning() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Linq.Enumerable.Sum(System.Collections.Generic.IEnumerable<int> source)"), Src("Shop.Report.Compute(int month)", "Report.cs", 55)], PoolWorkItem).Activity);

    [Fact]
    public void DispatcherInvokeFromAnotherThreadWaitsForTheUiThread()
    {
        var thread = WaitsForUi(7);
        var hint = DebugThreadsRules.Decide(thread.Frames);
        Assert.Equal(DebugThreadsActivity.WaitingForUiThread, hint.Activity);
        Assert.Equal("Dispatcher.Invoke", thread.Frames[hint.FrameIndex].ShortName);
        Assert.Equal("OrdersService.Report", thread.Frames[hint.CallerIndex].ShortName);
    }

    [Fact]
    public void DispatcherOperationWaitAloneWaitsForTheUiThread() =>
        Assert.Equal(DebugThreadsActivity.WaitingForUiThread, Decide(DispatcherInvokeWait.Take(4), [Src("Shop.Sync.Push()", "Sync.cs", 3)]).Activity);

    [Fact]
    public void SynchronizationContextSendWaitsForTheUiThread() =>
        Assert.Equal(DebugThreadsActivity.WaitingForUiThread, Decide(DispatcherInvokeWait,
            [F("System.Windows.Threading.DispatcherSynchronizationContext.Send(System.Threading.SendOrPostCallback d, object state)"), Src("Shop.Sync.Push()", "Sync.cs", 3)]).Activity);

    [Fact]
    public void DispatcherInvokeRunningInlineOnTheUiThreadIsNotAWait() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Windows.Threading.Dispatcher.Invoke(System.Action callback)"), Src("Shop.MainWindow.Refresh()", "MainWindow.xaml.cs", 60)], MessageLoop).Activity);

    [Fact]
    public void MonitorEnterIsAWaitForALock()
    {
        var thread = InLock(3);
        var hint = DebugThreadsRules.Decide(thread.Frames);
        Assert.Equal(DebugThreadsActivity.WaitingForLock, hint.Activity);
        Assert.Equal("Monitor.Enter", thread.Frames[hint.FrameIndex].ShortName);
        Assert.Equal("Cache.Get", thread.Frames[hint.CallerIndex].ShortName);
    }

    [Fact]
    public void MonitorWaitCalledByTheProgramIsAWaitForALock() =>
        Assert.Equal(DebugThreadsActivity.WaitingForLock, Decide([F("System.Threading.Monitor.Wait(object obj)"), Src("Shop.Queue.Take()", "Queue.cs", 8)]).Activity);

    [Fact]
    public void AMethodOfTheProgramsOwnMonitorClassIsNotALock() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("Shop.Diagnostics.Monitor.Enter(string area)"), Src("Shop.Startup.Run()", "Startup.cs", 9)]).Activity);

    [Fact]
    public void ASimilarlyNamedMethodIsNotALock() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Threading.Monitor.IsEntered(object obj)"), Src("Shop.Startup.Run()", "Startup.cs", 9)]).Activity);

    [Fact]
    public void WaitHandleWaitOneIsAWaitForASignal()
    {
        DebugThreadsFrame[] frames = [.. DispatcherInvokeWait.Take(2), Src("Shop.Worker.Loop()", "Worker.cs", 21)];
        Assert.Equal(DebugThreadsActivity.WaitingForSignal, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("WaitHandle.WaitOne", Deciding(frames));
    }

    [Fact]
    public void SemaphoreSlimWaitIsAWaitForASignalEvenWithAMonitorWaitAbove()
    {
        DebugThreadsFrame[] frames = [F("System.Threading.Monitor.Wait(object obj, int millisecondsTimeout)"), F("System.Threading.SemaphoreSlim.WaitUntilCountOrTimeout(int millisecondsTimeout, uint startTime, System.Threading.CancellationToken cancellationToken)"),
            F("System.Threading.SemaphoreSlim.Wait(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"), Src("Shop.Throttle.Enter()", "Throttle.cs", 5)];
        Assert.Equal(DebugThreadsActivity.WaitingForSignal, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("SemaphoreSlim.Wait", Deciding(frames));
    }

    [Fact]
    public void SemaphoreSlimWaitAsyncIsNotAWait() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Threading.SemaphoreSlim.WaitAsync()"), Src("Shop.Throttle.EnterAsync()", "Throttle.cs", 9)]).Activity);

    [Fact]
    public void ManualResetEventSlimAloneIsAWaitForASignal() =>
        Assert.Equal(DebugThreadsActivity.WaitingForSignal, Decide(TaskResultWait.Take(2), [Src("Shop.Gate.Pass()", "Gate.cs", 4)]).Activity);

    [Fact]
    public void ThreadSleepIsSleeping()
    {
        DebugThreadsFrame[] frames = [F("System.Threading.Thread.SleepInternal(int millisecondsTimeout)"), F("System.Threading.Thread.Sleep(int millisecondsTimeout)"), Src("Shop.Poller.Run()", "Poller.cs", 15)];
        Assert.Equal(DebugThreadsActivity.Sleeping, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("Thread.Sleep", Deciding(frames));
    }

    [Fact]
    public void ThreadSpinWaitIsNotSleeping() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Threading.Thread.SpinWait(int iterations)"), Src("Shop.Poller.Run()", "Poller.cs", 15)]).Activity);

    [Fact]
    public void ThreadJoinWaitsForAnotherThreadToEnd() =>
        Assert.Equal(DebugThreadsActivity.WaitingForThread, Decide([F("System.Threading.Thread.Join(int millisecondsTimeout)"), F("System.Threading.Thread.Join()"), Src("Shop.Startup.Stop()", "Startup.cs", 40)]).Activity);

    [Fact]
    public void AnIdlePoolThreadIsAnIdlePoolWorker()
    {
        var hint = DebugThreadsRules.Decide(IdlePool);
        Assert.Equal(DebugThreadsActivity.IdlePoolWorker, hint.Activity);
        Assert.False(hint.IsBlocked);
        Assert.Equal("WorkerThread.WorkerDoWork", IdlePool[hint.FrameIndex].ShortName);
        Assert.Equal(-1, hint.CallerIndex);
    }

    [Fact]
    public void AnIdleIoPollerIsAnIdlePoolWorker() =>
        Assert.Equal(DebugThreadsActivity.IdlePoolWorker, Decide([F("Interop.Kernel32.GetQueuedCompletionStatusEx(nint completionPort, Interop.Kernel32.OVERLAPPED_ENTRY* lpCompletionPortEntries, int ulCount, out int ulNumEntriesRemoved, int dwMilliseconds, bool fAlertable)"),
            F("System.Threading.PortableThreadPool.IOCompletionPoller.Poll()"), F("System.Threading.Thread.StartCallback()")]).Activity);

    [Fact]
    public void ThePoolsGateThreadIsIdle() =>
        Assert.Equal(DebugThreadsActivity.IdlePoolWorker, Decide([F("System.Threading.WaitHandle.WaitOneNoCheck(int millisecondsTimeout, bool useTrueTimeout)"), F("System.Threading.PortableThreadPool.GateThread.DelayHelper.Delay(System.Threading.AutoResetEvent delayEvent)"),
            F("System.Threading.PortableThreadPool.GateThread.GateThreadStart()"), F("System.Threading.Thread.StartCallback()")]).Activity);

    [Fact]
    public void APoolThreadBusyInsideThePoolsOwnLoopIsRunningNotIdle() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([F("System.Threading.PortableThreadPool.HillClimbing.Update(int currentThreadCount, double sampleDurationSeconds, int numCompletions, out int newThreadWaveMagnitude)")], IdlePool.Skip(3)).Activity);

    [Fact]
    public void APoolThreadWaitingForATaskInLibraryCodeIsNotIdle() =>
        Assert.Equal(DebugThreadsActivity.WaitingForTask, Decide(TaskResultWait, [F("Some.Library.Client.Fetch()")], PoolWorkItem).Activity);

    [Fact]
    public void ConsoleReadLineIsReadingOrWriting()
    {
        DebugThreadsFrame[] frames = [F("Interop.Kernel32.ReadFile(nint handle, byte* bytes, int numBytesToRead, out int numBytesRead, nint mustBeZero)"), F("System.IO.StdInReader.ReadLine()"),
            F("System.IO.SyncTextReader.ReadLine()"), F("System.Console.ReadLine()"), Src("Shop.Cli.Main(string[] args)", "Cli.cs", 6)];
        Assert.Equal(DebugThreadsActivity.ReadingOrWriting, DebugThreadsRules.Decide(frames).Activity);
        Assert.Equal("Console.ReadLine", Deciding(frames));
    }

    [Fact]
    public void ASocketReceiveIsReadingOrWriting() =>
        Assert.Equal(DebugThreadsActivity.ReadingOrWriting, Decide([F("System.Net.Sockets.Socket.Receive(System.Span<byte> buffer, System.Net.Sockets.SocketFlags socketFlags)"), Src("Shop.Link.Read()", "Link.cs", 33)]).Activity);

    [Fact]
    public void AFileStreamReadIsReadingOrWriting() =>
        Assert.Equal(DebugThreadsActivity.ReadingOrWriting, Decide([F("System.Private.CoreLib.dll!System.IO.FileStream.Read(byte[] buffer, int offset, int count)"), Src("Shop.Import.Load()", "Import.cs", 12)]).Activity);

    [Fact]
    public void AnEmptyStackHasNoManagedFrames() => Assert.Equal(DebugThreadsActivity.NoStack, DebugThreadsRules.Decide([]).Activity);

    [Fact]
    public void OnlyNativeFramesAreNoManagedFrames() => Assert.Equal(DebugThreadsActivity.NoStack, Decide([F("[Native Frames]")]).Activity);

    [Fact]
    public void AStackOfUnknownFramesWithoutSourceIsRunning() => Assert.Equal(DebugThreadsActivity.Running, Decide([F("Vendor.Engine.Tick()"), F("Vendor.Engine.Loop()")]).Activity);

    [Fact]
    public void AWaitBelowTheProgramsOwnCodeDoesNotCount() =>
        Assert.Equal(DebugThreadsActivity.Running, Decide([Src("Shop.Cache.Fill()", "Cache.cs", 3)], TaskResultWait, [Src("Shop.Cache.Get()", "Cache.cs", 9)]).Activity);

    [Fact]
    public void TheCallerIsTheProgramsCodeNearestBelowTheWait()
    {
        var hint = Decide([F("System.Threading.Thread.Sleep(int millisecondsTimeout)"), F("Some.Library.Retry.Wait()")], [Src("Shop.Sync.Run()", "Sync.cs", 44)]);
        Assert.Equal((0, 2), (hint.FrameIndex, hint.CallerIndex));
    }

    [Theory]
    [InlineData(DebugThreadsActivity.Running, "running")]
    [InlineData(DebugThreadsActivity.WaitingForLock, "waiting for a lock")]
    [InlineData(DebugThreadsActivity.WaitingForUiThread, "waiting for the UI thread")]
    [InlineData(DebugThreadsActivity.WaitingForSignal, "waiting for a signal")]
    [InlineData(DebugThreadsActivity.Sleeping, "sleeping")]
    [InlineData(DebugThreadsActivity.WaitingForThread, "waiting for another thread to end")]
    [InlineData(DebugThreadsActivity.IdlePoolWorker, "idle pool worker")]
    [InlineData(DebugThreadsActivity.ReadingOrWriting, "reading or writing")]
    public void EachActivityIsSaidInPlainWords(DebugThreadsActivity activity, string text) => Assert.Equal(text, DebugThreadsRules.Describe(activity));
}

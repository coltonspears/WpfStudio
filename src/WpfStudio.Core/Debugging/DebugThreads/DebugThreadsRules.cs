namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>
/// Says in words what a thread is doing, from the top of its stack. Only the frames above the thread's own code count: a frame
/// with source, or the loop that hands a thread its work (the dispatcher's message loop, the thread pool's), ends them. Among
/// the waits there, the one nearest the calling code decides: a <c>Task.Wait</c> is reported as waiting for a task even though
/// it waits on an event inside, and a pool thread whose own code is on top is running, whatever <c>Task</c> frames lie below it.
/// </summary>
public static class DebugThreadsRules
{
    public static string Describe(DebugThreadsActivity activity) => activity switch
    {
        DebugThreadsActivity.WaitingForLock => "waiting for a lock",
        DebugThreadsActivity.WaitingForTask => "waiting for a task: synchronous wait on asynchronous code",
        DebugThreadsActivity.WaitingForUiThread => "waiting for the UI thread",
        DebugThreadsActivity.WaitingForSignal => "waiting for a signal",
        DebugThreadsActivity.Sleeping => "sleeping",
        DebugThreadsActivity.WaitingForThread => "waiting for another thread to end",
        DebugThreadsActivity.IdlePoolWorker => "idle pool worker",
        DebugThreadsActivity.WaitingForMessages => "waiting for messages",
        DebugThreadsActivity.ReadingOrWriting => "reading or writing",
        DebugThreadsActivity.NoStack => "no managed frames",
        _ => "running",
    };

    public static DebugThreadsWaitHint Decide(IReadOnlyList<DebugThreadsFrame> frames)
    {
        if (frames.Count == 0 || frames.All(frame => DebugThreadsFrameNames.IsPlaceholder(frame.Name))) return new(DebugThreadsActivity.NoStack);
        var names = frames.Select(frame => DebugThreadsName.Of(frame.Name)).ToArray();
        var end = 0;
        while (end < frames.Count && !frames[end].HasSource && !Loops.Contains(names[end])) end++;

        var matches = new List<(int Index, Rule Rule)>();
        for (var index = 0; index < end; index++) if (Find(names[index]) is { } rule) matches.Add((index, rule));
        // TaskAwaiter.GetResult, Dispatcher.Invoke and the like only wait when a wait is running above them; otherwise they return at once.
        // WPF's Dispatcher.Invoke also runs on the UI thread itself, under every handler; only a DispatcherOperation.Wait above it means it waits.
        var valid = matches.Where(match => match.Rule.RequiredAbove is { } required ? Enumerable.Range(0, match.Index).Any(index => DebugThreadsFrameNames.Matches(names[index].Normalized, required))
            : !match.Rule.NeedsWaitAbove || matches.Any(other => other.Index < match.Index)).ToList();
        bool OnlyIdleAbove(bool primitivesToo) => Enumerable.Range(0, end).All(index => names[index].IsPlaceholder || Idle.Contains(names[index])
            || (primitivesToo && valid.Any(match => match.Index == index && !match.Rule.IsWrapper)));
        var parked = end < frames.Count && Loops.TryFind(names[end], out var loop) && loop == LoopKind.PoolPark;
        if (parked && valid.All(match => !match.Rule.IsWrapper) && OnlyIdleAbove(primitivesToo: true)) return new(DebugThreadsActivity.IdlePoolWorker, end);
        if (valid.Count > 0)
        {
            // The code that made the call is the frame that ended the run, when it is the program's own and not a loop.
            var (index, rule) = valid[^1];
            return new(rule.Activity, index, end < frames.Count && frames[end].HasSource ? end : -1);
        }
        // A UI thread is idle only when nothing but the wait for the next message is above its loop.
        if (end < frames.Count && Loops.TryFind(names[end], out var ended) && ended == LoopKind.MessageLoop && OnlyIdleAbove(primitivesToo: false)) return new(DebugThreadsActivity.WaitingForMessages, end);
        return new(DebugThreadsActivity.Running);
    }

    private static Rule? Find(DebugThreadsName name) => Index.TryFind(name, out var rule) ? rule : null;

    /// <param name="IsWrapper">An API the program calls to wait (Task.Wait, Thread.Sleep), as opposed to a primitive those use inside.</param>
    /// <param name="NeedsWaitAbove">Waits only when another wait is running above it.</param>
    /// <param name="RequiredAbove">Waits only when this frame is running above it.</param>
    private sealed record Rule(string Frame, DebugThreadsActivity Activity, bool IsWrapper, bool NeedsWaitAbove = false, string? RequiredAbove = null);

    private static Rule Primitive(string frame, DebugThreadsActivity activity) => new(frame, activity, IsWrapper: false);
    private static Rule Wrapper(string frame, DebugThreadsActivity activity, bool needsWaitAbove = false) => new(frame, activity, IsWrapper: true, needsWaitAbove);
    private static Rule DispatcherCall(string frame) => new(frame, DebugThreadsActivity.WaitingForUiThread, IsWrapper: true, RequiredAbove: DispatcherWait);
    private const string DispatcherWait = "System.Windows.Threading.DispatcherOperation.Wait";

    private static readonly Rule[] Rules =
    [
        Primitive("System.Threading.Monitor.Enter*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Monitor.ReliableEnter*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Monitor.TryEnter*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Monitor.Wait*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Monitor.ObjWait", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Lock.Enter*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.Lock.TryEnter*", DebugThreadsActivity.WaitingForLock),
        Primitive("System.Threading.SpinLock.Enter*", DebugThreadsActivity.WaitingForLock),
        Wrapper("System.Threading.ReaderWriterLockSlim.Enter*", DebugThreadsActivity.WaitingForLock),
        Wrapper("System.Threading.ReaderWriterLockSlim.TryEnter*", DebugThreadsActivity.WaitingForLock),

        Primitive("System.Threading.WaitHandle.WaitOne*", DebugThreadsActivity.WaitingForSignal),
        Primitive("System.Threading.WaitHandle.WaitAny*", DebugThreadsActivity.WaitingForSignal),
        Primitive("System.Threading.WaitHandle.WaitAll*", DebugThreadsActivity.WaitingForSignal),
        Primitive("System.Threading.WaitHandle.WaitMultiple*", DebugThreadsActivity.WaitingForSignal),
        Primitive("System.Threading.WaitHandle.SignalAndWait*", DebugThreadsActivity.WaitingForSignal),
        Primitive("System.Threading.ManualResetEventSlim.Wait", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Threading.SemaphoreSlim.Wait", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Threading.SemaphoreSlim.WaitCore", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Threading.SemaphoreSlim.WaitUntilCountOrTimeout", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Threading.CountdownEvent.Wait", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Threading.Barrier.SignalAndWait*", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Collections.Concurrent.BlockingCollection.Take", DebugThreadsActivity.WaitingForSignal),
        Wrapper("System.Collections.Concurrent.BlockingCollection.TryTake*", DebugThreadsActivity.WaitingForSignal),

        Wrapper("System.Threading.Tasks.Task.Wait", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.WaitAll*", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.WaitAny*", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.WaitCore", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.InternalWait*", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.SpinThenBlockingWait", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.get_Result", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Threading.Tasks.Task.GetResultCore", DebugThreadsActivity.WaitingForTask),
        Wrapper("System.Runtime.CompilerServices.TaskAwaiter.GetResult", DebugThreadsActivity.WaitingForTask, needsWaitAbove: true),
        Wrapper("System.Runtime.CompilerServices.TaskAwaiter.HandleNonSuccessAndDebuggerNotification", DebugThreadsActivity.WaitingForTask, needsWaitAbove: true),
        Wrapper("System.Runtime.CompilerServices.TaskAwaiter.ValidateEnd", DebugThreadsActivity.WaitingForTask, needsWaitAbove: true),
        Wrapper("System.Runtime.CompilerServices.ConfiguredTaskAwaitable.ConfiguredTaskAwaiter.GetResult", DebugThreadsActivity.WaitingForTask, needsWaitAbove: true),

        Wrapper(DispatcherWait, DebugThreadsActivity.WaitingForUiThread),
        DispatcherCall("System.Windows.Threading.Dispatcher.Invoke*"),
        DispatcherCall("System.Windows.Threading.DispatcherSynchronizationContext.Send"),
        Wrapper("System.Threading.SynchronizationContext.Send", DebugThreadsActivity.WaitingForUiThread, needsWaitAbove: true),
        Wrapper("System.Windows.Forms.WindowsFormsSynchronizationContext.Send", DebugThreadsActivity.WaitingForUiThread, needsWaitAbove: true),
        Wrapper("System.Windows.Forms.Control.Invoke*", DebugThreadsActivity.WaitingForUiThread, needsWaitAbove: true),
        Wrapper("System.Windows.Forms.Control.MarshaledInvoke", DebugThreadsActivity.WaitingForUiThread, needsWaitAbove: true),

        Wrapper("System.Threading.Thread.Sleep*", DebugThreadsActivity.Sleeping),
        Wrapper("System.Threading.Thread.Join*", DebugThreadsActivity.WaitingForThread),

        Wrapper("System.IO.FileStream.Read*", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.FileStream.Write*", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.FileStream.Flush", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.RandomAccess.ReadAtOffset", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.RandomAccess.WriteAtOffset", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.Pipes.PipeStream.Read", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.Pipes.PipeStream.Write", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.IO.Pipes.NamedPipeServerStream.WaitForConnection", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.Socket.Receive*", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.Socket.Send*", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.Socket.Accept", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.Socket.Connect", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.Socket.Poll", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.NetworkStream.Read", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Sockets.NetworkStream.Write", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Net.Http.HttpClient.Send", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Console.ReadLine", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Console.ReadKey", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("System.Console.Read", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("Interop.Kernel32.ReadFile", DebugThreadsActivity.ReadingOrWriting),
        Wrapper("Interop.Kernel32.WriteFile", DebugThreadsActivity.ReadingOrWriting),
    ];

    /// <summary>The dispatcher's message loop: a thread running it is a UI thread.</summary>
    internal static readonly string[] MessageLoopFrames =
    [
        "System.Windows.Threading.Dispatcher.PushFrameImpl", "System.Windows.Threading.Dispatcher.PushFrame", "System.Windows.Threading.Dispatcher.Run",
        "System.Windows.Application.RunDispatcher", "System.Windows.Application.RunInternal", "System.Windows.Application.Run",
        "System.Windows.Forms.Application.ThreadContext.RunMessageLoop*", "System.Windows.Forms.Application.Run",
    ];

    /// <summary>Where a pool thread waits for work: with nothing but the wait above, it is idle.</summary>
    internal static readonly string[] PoolParkFrames =
    [
        "System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart", "System.Threading.PortableThreadPool.WorkerThread.WorkerDoWork",
        "System.Threading.PortableThreadPool.GateThread.GateThreadStart", "System.Threading.PortableThreadPool.IOCompletionPoller.Poll",
        "System.Threading.PortableThreadPool.WaitThread.WaitThreadStart",
    ];

    /// <summary>Where a pool thread runs one work item: what is above it is that item's work.</summary>
    internal static readonly string[] WorkItemFrames = ["System.Threading.ThreadPoolWorkQueue.Dispatch*", "System.Threading.ThreadPoolTypedWorkItemQueue.*"];

    /// <summary>The waits for the next message or the next work item, which mean the thread has nothing to do.</summary>
    private static readonly string[] IdleMachinery =
    [
        "System.Windows.Threading.Dispatcher.GetMessage", "MS.Win32.UnsafeNativeMethods.GetMessageW", "MS.Win32.UnsafeNativeMethods.IntGetMessageW",
        "MS.Win32.UnsafeNativeMethods.MsgWaitForMultipleObjectsEx", "MS.Win32.UnsafeNativeMethods.IntMsgWaitForMultipleObjectsEx", "Interop.User32.GetMessageW",
        "System.Threading.LowLevelLifoSemaphore.*", "System.Threading.LowLevelMonitor.*", "System.Threading.LowLevelLock.*", "Interop.Kernel32.GetQueuedCompletionStatus*",
        "System.Threading.PortableThreadPool.GateThread.DelayHelper.*", "System.Threading.WaitSubsystem.*",
    ];

    private enum LoopKind { MessageLoop, PoolPark, WorkItem }
    private static readonly DebugThreadsRuleIndex<Rule> Index = new(Rules.Select(rule => (rule.Frame, rule)));

    private static readonly DebugThreadsRuleIndex<LoopKind> Loops = new([.. MessageLoopFrames.Select(rule => (rule, LoopKind.MessageLoop)),
        .. PoolParkFrames.Select(rule => (rule, LoopKind.PoolPark)), .. WorkItemFrames.Select(rule => (rule, LoopKind.WorkItem))]);

    private static readonly DebugThreadsRuleIndex<bool> Idle = new(IdleMachinery.Select(rule => (rule, true)));
}

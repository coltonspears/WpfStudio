namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>One frame of a thread's stack as the debugger names it. A frame without a file or a line is code without source, such as the runtime's.</summary>
public sealed record DebugThreadsFrame(string Name, string? Path = null, int Line = 0)
{
    public bool HasSource => !string.IsNullOrEmpty(Path) && Line > 0;
    /// <summary>The file name and line, as the call stack shows them; empty without source.</summary>
    public string Location => HasSource ? $"{FileName(Path!)}:{Line}" : "";
    /// <summary>The type and method, such as <c>OrdersViewModel.Load</c>, for sentences and narrow columns.</summary>
    public string ShortName => DebugThreadsFrameNames.Short(Name);

    // The debugger reports Windows paths; read them the same way wherever this runs.
    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
}

/// <summary>A thread of the stopped program with its stack, top frame first.</summary>
/// <param name="IsTruncated">The stack is deeper than the frames that were read.</param>
/// <param name="Error">Why its stack could not be read; the thread is still listed.</param>
public sealed record DebugThreadsThread(int Id, string Name, IReadOnlyList<DebugThreadsFrame> Frames, bool IsTruncated = false, string? Error = null)
{
    /// <summary>The name, or "Thread 12" for a thread without one.</summary>
    public string Title => DebugThreadsKinds.HasMeaningfulName(Name) ? Name : $"Thread {Id}";
}

/// <summary>Every thread read at one stop.</summary>
/// <param name="CurrentThreadId">The debugger's current thread: the one that stopped, or the one chosen since.</param>
/// <param name="TotalThreads">How many threads the program has; more than <see cref="Threads"/> holds when the read stopped at its limit.</param>
public sealed record DebugThreadsSnapshot(int CurrentThreadId, IReadOnlyList<DebugThreadsThread> Threads, int TotalThreads)
{
    public static DebugThreadsSnapshot Empty { get; } = new(0, [], 0);
}

/// <summary>What a thread is, decided from its name and the bottom of its stack.</summary>
public enum DebugThreadsKind { Ui, Main, PoolWorker, Finalizer, Timer, Named, Other }

/// <summary>What a thread is doing, decided from the top of its stack.</summary>
public enum DebugThreadsActivity
{
    Running,
    WaitingForLock,
    WaitingForTask,
    WaitingForUiThread,
    WaitingForSignal,
    Sleeping,
    WaitingForThread,
    IdlePoolWorker,
    WaitingForMessages,
    ReadingOrWriting,
    NoStack,
}

/// <summary>What a thread is doing and the frame that says so.</summary>
/// <param name="FrameIndex">The frame that decided it, counted from the top; -1 when no frame did.</param>
/// <param name="CallerIndex">The frame with source just below the waits, which is the code that made the call; -1 when there is none.</param>
public sealed record DebugThreadsWaitHint(DebugThreadsActivity Activity, int FrameIndex = -1, int CallerIndex = -1)
{
    public string Text => DebugThreadsRules.Describe(Activity);

    /// <summary>True for a thread that cannot go on until something else happens; an idle thread is not blocked.</summary>
    public bool IsBlocked => Activity is DebugThreadsActivity.WaitingForLock or DebugThreadsActivity.WaitingForTask or DebugThreadsActivity.WaitingForUiThread
        or DebugThreadsActivity.WaitingForSignal or DebugThreadsActivity.Sleeping or DebugThreadsActivity.WaitingForThread or DebugThreadsActivity.ReadingOrWriting;
}

/// <summary>A thread with what was decided about it.</summary>
/// <param name="TopFrameIndex">The top frame that has source, else the top frame; -1 for an empty stack.</param>
/// <param name="HasSolutionCode">Some frame has source in the solution's folder (any source when the folder is not known).</param>
public sealed record DebugThreadsInfo(DebugThreadsThread Thread, DebugThreadsKind Kind, DebugThreadsWaitHint Hint, int TopFrameIndex, bool HasSolutionCode)
{
    public int Id => Thread.Id;
    public DebugThreadsFrame? TopFrame => TopFrameIndex >= 0 ? Thread.Frames[TopFrameIndex] : null;
    public DebugThreadsFrame? DecidingFrame => Hint.FrameIndex >= 0 ? Thread.Frames[Hint.FrameIndex] : null;
    public DebugThreadsFrame? CallerFrame => Hint.CallerIndex >= 0 ? Thread.Frames[Hint.CallerIndex] : null;
    public string KindText => DebugThreadsKinds.Describe(Kind);
    /// <summary>The top frame as one line: <c>OrdersViewModel.Load · OrdersViewModel.cs:42</c>.</summary>
    public string TopFrameText => TopFrame is { } top ? top.ShortName + (top.HasSource ? " · " + top.Location : "") : Thread.Error is { } error ? "Stack not read: " + error : "No frames";
}

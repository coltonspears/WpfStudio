using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// Turns the scheduler's context switches into the time a process's threads spent off a processor. Windows logs a
/// switch with the stack of the thread that gets the processor, so a wait is known when it ends: it lasted from the
/// thread's switch out to this switch in, and the stack says where it was. A thread that never runs again within the
/// recording therefore leaves no trace of its last wait.
/// </summary>
internal sealed class EtwThreadTime(TraceModelBuilder builder)
{
    /// <summary>Wait reasons of the Windows kernel that say something without a managed frame to go by.</summary>
    public const int DelayExecution = 4, UserRequest = 6, WrDelayExecution = 11, WrUserRequest = 13;
    /// <summary>The thread state Windows reports for a thread that blocked, as opposed to one that lost its processor to another.</summary>
    public const int Waiting = 5;
    /// <summary>A wait becomes samples this long at most, so a time range cuts it where the range ends.</summary>
    public const double MinSliceMs = 5, MaxSliceMs = 20;
    /// <summary>A thread that is handed a lock and loses it to another before it runs waits again at once: waits this close together at one place are one wait.</summary>
    public const double SameWaitMs = 1;
    private const int MaxSlices = 2_000_000;
    private readonly Dictionary<int, (double Since, bool Waiting, int Reason)> _out = [];
    private readonly Dictionary<int, double> _started = [];
    private readonly HashSet<int> _seen = [];
    private readonly HashSet<int> _contending = [];
    private readonly HashSet<int> _gone = [];
    /// <summary>When the runtime had the program's threads suspended, for a garbage collection mostly.</summary>
    private readonly List<(double Start, double End)> _pauses = [];
    private readonly List<(int Thread, double Start, double End, int Stack, TraceThreadState State, bool Shaped)> _intervals = [];
    private double _total;

    /// <summary>A thread created while recording: its first wait starts here, not at the start of the recording.</summary>
    public void Started(int threadId, double timeMs)
    {
        Ended(threadId);
        _gone.Remove(threadId);
        _started[threadId] = timeMs;
    }

    /// <summary>
    /// The thread has said it is ending. Windows still schedules it while it is taken down, and may give its id to
    /// another thread afterwards: until one starts with this id, a switch says nothing about a thread of the program.
    /// </summary>
    public void Ended(int threadId)
    {
        _out.Remove(threadId);
        _started.Remove(threadId);
        _seen.Remove(threadId);
        _contending.Remove(threadId);
        _gone.Add(threadId);
    }

    /// <summary>
    /// The runtime says the thread starts to wait for a lock another thread holds, or that it has the lock. The desktop
    /// runtime says so for a lock that was waited for before; the first wait for a lock it does not report, and that
    /// one is recognized by where the thread waits (<see cref="TraceModelBuilder.BlocksInRuntime"/>).
    /// </summary>
    public void Contending(int threadId, bool waiting)
    {
        if (waiting) _contending.Add(threadId);
        else _contending.Remove(threadId);
    }

    /// <summary>
    /// The runtime had the program's threads suspended over this time. A thread it stopped in the middle of a method
    /// waits inside the runtime with nothing to tell that from a lock, except that the wait began while this went on.
    /// </summary>
    public void Paused(double startMs, double endMs) => _pauses.Add((startMs, endMs));

    /// <summary>A processor sample: the thread is running, whatever was assumed about it.</summary>
    public void Ran(int threadId) => _seen.Add(threadId);

    /// <param name="waiting">The thread blocked. False when it was preempted and still wants to run.</param>
    /// <param name="reason">The kernel's wait reason.</param>
    public void SwitchedOut(int threadId, double timeMs, bool waiting, int reason)
    {
        if (_gone.Contains(threadId)) return;
        _seen.Add(threadId);
        _out[threadId] = (timeMs, waiting, reason);
    }

    /// <param name="stack">Where the thread resumes, which is where it had been since it lost the processor.</param>
    /// <param name="managed">The stack has a managed frame.</param>
    public void SwitchedIn(int threadId, double timeMs, int stack, bool managed)
    {
        if (_gone.Contains(threadId)) return;
        if (_out.Remove(threadId, out var left)) Add(threadId, left.Since, timeMs, stack, managed, left.Waiting, left.Reason);
        // The first sight of a thread that was off the processor when recording started (or since it was created):
        // nothing says why, but where it resumes is where it had been all along.
        else if (!_seen.Contains(threadId)) Add(threadId, _started.GetValueOrDefault(threadId), timeMs, stack, managed, waiting: true, reason: -1);
        _seen.Add(threadId);
    }

    /// <summary>
    /// Adds every wait to the model as samples of at most one slice each, and returns the waits for a lock that only
    /// their place gave away: the runtime reported no event for them, so the caller makes one.
    /// </summary>
    public IReadOnlyList<(int Thread, double StartMs, double EndMs, int Stack)> Complete()
    {
        var locks = new List<(int Thread, double StartMs, double EndMs, int Stack)>();
        var latest = new Dictionary<int, int>();
        double slice = Math.Clamp(_total / MaxSlices, MinSliceMs, MaxSliceMs);
        foreach (var (thread, start, end, stack, known, shaped) in _intervals)
        {
            var state = known;
            if (shaped && WasPaused(start)) state = TraceThreadState.Waiting;
            else if (shaped)
            {
                if (latest.TryGetValue(thread, out int index) && locks[index].Stack == stack && start - locks[index].EndMs <= SameWaitMs) locks[index] = locks[index] with { EndMs = end };
                else { latest[thread] = locks.Count; locks.Add((thread, start, end, stack)); }
            }
            for (double time = start; time < end; time += slice)
                builder.AddSample(time, thread, stack, state, Math.Min(slice, end - time));
        }
        _intervals.Clear();
        return locks;
    }

    private bool WasPaused(double timeMs)
    {
        foreach (var (start, end) in _pauses) if (timeMs >= start && timeMs <= end) return true;
        return false;
    }

    private void Add(int threadId, double start, double end, int stack, bool managed, bool waiting, int reason)
    {
        if (!(end > start)) return;
        // A preempted thread was in the middle of something: that time is the code's, as it is for the user who waits
        // for it. A thread without a managed frame that blocks is a runtime or native helper between jobs.
        bool shaped = false;
        TraceThreadState state;
        if (!waiting) state = managed ? TraceThreadState.Running : TraceThreadState.Native;
        else if (!managed) state = TraceThreadState.Idle;
        else if (_contending.Contains(threadId)) state = TraceThreadState.Lock;
        else if (builder.WaitKind(stack) is { } named) state = named;
        // No frame names the wait, and the runtime announced no lock: a method that blocks inside the runtime is entering one all the same.
        else if (reason is UserRequest or WrUserRequest && builder.BlocksInRuntime(stack)) (state, shaped) = (TraceThreadState.Lock, true);
        else state = reason switch
        {
            // Waiting for a window message: a message loop this build has no name for, such as a native dialog's.
            WrUserRequest => TraceThreadState.Idle,
            DelayExecution or WrDelayExecution => TraceThreadState.Sleep,
            _ => TraceThreadState.Waiting,
        };
        _intervals.Add((threadId, start, end, builder.WaitStack(stack), state, shaped));
        _total += end - start;
    }
}

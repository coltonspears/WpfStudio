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
    public const int DelayExecution = 4, WrDelayExecution = 11, WrUserRequest = 13;
    /// <summary>The thread state Windows reports for a thread that blocked, as opposed to one that lost its processor to another.</summary>
    public const int Waiting = 5;
    /// <summary>A wait becomes samples this long at most, so a time range cuts it where the range ends.</summary>
    public const double MinSliceMs = 5, MaxSliceMs = 20;
    /// <summary>A thread that waited for a lock says so the moment it has it: this long after the wait at most, to allow for losing the processor in between.</summary>
    public const double LockReportMs = 5;
    private const int MaxSlices = 2_000_000;
    private readonly Dictionary<int, (double Since, bool Waiting, int Reason)> _out = [];
    private readonly Dictionary<int, double> _started = [];
    private readonly HashSet<int> _seen = [];
    private readonly HashSet<int> _contending = [];
    private readonly HashSet<int> _gone = [];
    /// <summary>Per thread, its latest waits in a row at one place: what a lock that was waited for more than once looks like.</summary>
    private readonly Dictionary<int, List<int>> _waits = [];
    private readonly List<(int Thread, double Start, double End, int Stack, TraceThreadState State)> _intervals = [];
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
        _waits.Remove(threadId);
        _gone.Add(threadId);
    }

    /// <summary>
    /// The runtime says the thread starts to wait for a lock another thread holds. A lock is entered without a frame
    /// that says so, and then this is all that tells a lock from any other wait.
    /// </summary>
    public void Contending(int threadId) => _contending.Add(threadId);

    /// <summary>
    /// The runtime says the thread has the lock it waited for. The desktop runtime often says only this, and not when
    /// the wait began: then the wait is the one the thread has just come out of, and it is returned.
    /// </summary>
    public (double StartMs, double EndMs, int Stack)? Contended(int threadId, double timeMs)
    {
        bool announced = _contending.Remove(threadId);
        if (!_waits.Remove(threadId, out var run) || announced || timeMs - _intervals[run[^1]].End > LockReportMs) return null;
        foreach (int index in run) _intervals[index] = _intervals[index] with { State = TraceThreadState.Lock };
        return (_intervals[run[0]].Start, _intervals[run[^1]].End, _intervals[run[0]].Stack);
    }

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

    /// <summary>Adds every wait to the model as samples of at most one slice each.</summary>
    public void Complete()
    {
        double slice = Math.Clamp(_total / MaxSlices, MinSliceMs, MaxSliceMs);
        foreach (var (thread, start, end, stack, state) in _intervals)
            for (double time = start; time < end; time += slice)
                builder.AddSample(time, thread, stack, state, Math.Min(slice, end - time));
        _intervals.Clear();
    }

    private void Add(int threadId, double start, double end, int stack, bool managed, bool waiting, int reason)
    {
        if (!(end > start)) return;
        // A preempted thread was in the middle of something: that time is the code's, as it is for the user who waits
        // for it. A thread without a managed frame that blocks is a runtime or native helper between jobs.
        var state = !waiting ? (managed ? TraceThreadState.Running : TraceThreadState.Native)
            : !managed ? TraceThreadState.Idle
            : _contending.Contains(threadId) ? TraceThreadState.Lock
            : builder.WaitKind(stack) ?? reason switch
            {
                // Waiting for a window message: a message loop this build has no name for, such as a native dialog's.
                WrUserRequest => TraceThreadState.Idle,
                DelayExecution or WrDelayExecution => TraceThreadState.Sleep,
                _ => TraceThreadState.Waiting,
            };
        stack = builder.WaitStack(stack);
        // Being kept off a processor in between does not make two waits at one place two things.
        if (waiting)
        {
            if (!managed) _waits.Remove(threadId);
            else
            {
                if (!_waits.TryGetValue(threadId, out var run)) _waits[threadId] = run = [];
                if (run.Count > 0 && _intervals[run[0]].Stack != stack) run.Clear();
                run.Add(_intervals.Count);
            }
        }
        _intervals.Add((threadId, start, end, stack, state));
        _total += end - start;
    }
}

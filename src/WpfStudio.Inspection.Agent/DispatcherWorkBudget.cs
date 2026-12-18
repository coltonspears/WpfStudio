using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WpfStudio.Inspection.Agent;

/// <summary>
/// Limits the inspector's work on an application's dispatcher by the time the dispatcher thread spends running, read from the
/// thread's own processor time. A thread that the machine did not schedule, or that the runtime suspended, did none of the
/// work. Counted by the clock, one such pause on a busy CI runner used up a window's half second while the tree walk was still
/// on the window itself, and the snapshot returned that window with nothing in it.
/// The deadline still limits clock time, so a thread that rarely gets to run stops and returns what it has read well before the
/// two-second dispatcher call gives up on it. Create and check a budget on one thread, within one dispatcher callback.
/// </summary>
internal sealed class DispatcherWorkBudget
{
    private readonly TimeSpan _work;
    private readonly long _deadline;
    private readonly TimeSpan? _startTime;
    private long _nextReading;
    private bool _spent;

    /// <param name="work">How long the thread may run.</param>
    /// <param name="deadline">A <see cref="Stopwatch"/> timestamp, from <see cref="Deadline"/>.</param>
    public DispatcherWorkBudget(TimeSpan work, long deadline)
    {
        _work = work;
        _deadline = deadline;
        _startTime = ThreadTime();
        // The thread cannot run for longer than the time that passes, so its time is not read before then.
        _nextReading = Math.Min(After(Stopwatch.GetTimestamp(), work), deadline);
    }

    public static long Deadline(TimeSpan fromNow) => After(Stopwatch.GetTimestamp(), fromNow);

    /// <summary>The budget ran out at its deadline, before the thread had run for the whole of it.</summary>
    public bool DeadlinePassed { get; private set; }

    /// <summary>The thread has run for the whole budget, or the deadline has passed. Once true, it stays true.</summary>
    public bool IsSpent
    {
        get
        {
            if (_spent) return true;
            long now = Stopwatch.GetTimestamp();
            if (now < _nextReading) return false;
            if (now >= _deadline) return _spent = DeadlinePassed = true;
            // Without the thread's time, the clock counts, as it did before.
            var remaining = _startTime is { } start && ThreadTime() is { } current ? _work - (current - start) : TimeSpan.Zero;
            if (remaining <= TimeSpan.Zero) return _spent = true;
            _nextReading = Math.Min(After(now, remaining), _deadline);
            return false;
        }
    }

    private static long After(long timestamp, TimeSpan time) => timestamp + (long)(time.TotalSeconds * Stopwatch.Frequency);

    // Kernel and user time, in the 100-nanosecond units of TimeSpan ticks.
    private static TimeSpan? ThreadTime() =>
        GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user) ? TimeSpan.FromTicks(kernel + user) : null;

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}

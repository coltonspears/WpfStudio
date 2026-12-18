namespace WpfStudio.Runtime.Debugging;

/// <summary>A thread of the stopped program with the frames read for it, top first.</summary>
/// <param name="IsTruncated">The read stopped at its frame limit, so the stack may go deeper.</param>
/// <param name="Error">Why the debugger could not give this thread's stack; null when it did.</param>
public sealed record DebugThreadsStack(int Id, string Name, IReadOnlyList<DebugFrame> Frames, bool IsTruncated, string? Error);

/// <summary>Every thread read at one stop.</summary>
/// <param name="CurrentThreadId">The debugger's current thread when the read started.</param>
/// <param name="TotalThreads">How many threads the debugger listed; more than <see cref="Threads"/> holds when the read stopped at its limit.</param>
public sealed record DebugThreadsReading(int CurrentThreadId, IReadOnlyList<DebugThreadsStack> Threads, int TotalThreads);

/// <summary>How far a read of every thread has got: <paramref name="Reading"/> is the 1-based thread being read now.</summary>
public sealed record DebugThreadsProgress(int Reading, int Total);

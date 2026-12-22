namespace WpfStudio.Runtime.Debugging;

/// <summary>Every thread of the stopped program with its stack, for the view that shows them all at once.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>
    /// Asks the debugger for its threads, then for each thread's stack, one thread after another so the adapter is never
    /// flooded, up to <paramref name="maxThreads"/> threads of <paramref name="maxFrames"/> frames. A thread whose stack the
    /// adapter refuses is kept with the reason. Runs on the UI thread, like the pane's own reads.
    /// </summary>
    /// <exception cref="InvalidOperationException">The program is not stopped, or runs on while it is read.</exception>
    public async Task<DebugThreadsReading> ReadAllThreadsAsync(int maxThreads, int maxFrames, IProgress<DebugThreadsProgress>? progress, CancellationToken cancellationToken)
    {
        int version = StoppedVersion(), current = threadId;
        var threads = await client.GetThreadsAsync(cancellationToken);
        RequireStillStopped(version);
        var count = Math.Min(threads.Count, Math.Max(0, maxThreads));
        var stacks = new List<DebugThreadsStack>(count);
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new(index + 1, count));
            var thread = threads[index];
            IReadOnlyList<DebugFrame> frames;
            string? error = null;
            try
            {
                frames = await client.GetStackTraceAsync(thread.Id, maxFrames, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                frames = [];
                error = ex.Message;
            }
            RequireStillStopped(version);
            stacks.Add(new(thread.Id, thread.Name, frames, frames.Count >= maxFrames, error));
        }
        return new(current, stacks, threads.Count);
    }
}

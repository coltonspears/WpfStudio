using WpfStudio.Core.Debugging.DebugThreads;

namespace WpfStudio.App.Features.DebugThreads;

/// <summary>Where the threads view reads threads and stacks from, and how it makes a thread the debugger's current one. Used on the UI thread.</summary>
public interface IDebugThreadsSource
{
    bool IsActive { get; }
    bool IsStopped { get; }
    /// <summary>The program stopped again, ran on, or its session ended. Raised on the UI thread once the debugger's own state has settled.</summary>
    event Action? StateChanged;
    /// <summary>Every thread and its stack, one thread after another; <paramref name="progress"/> gets the thread being read and the count.</summary>
    /// <exception cref="InvalidOperationException">The program is not stopped, or ran on while it was read.</exception>
    Task<DebugThreadsSnapshot> ReadAsync(int maxThreads, int maxFrames, Action<int, int> progress, CancellationToken cancellationToken);
    /// <summary>Makes the thread the debugger's current one and selects its frame at <paramref name="frameIndex"/> (from the top), which shows its source. -1 selects only the thread.</summary>
    Task SelectFrameAsync(int threadId, int frameIndex, CancellationToken cancellationToken);
}

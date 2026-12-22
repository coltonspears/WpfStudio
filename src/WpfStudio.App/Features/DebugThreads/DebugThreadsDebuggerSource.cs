using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugThreads;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Features.DebugThreads;

/// <summary>
/// The debugger as a source of threads. A new stop is seen when the debugger lists its threads again, which it does on
/// every stop after its own state is set; a run or the session's end is seen on its state flags.
/// </summary>
public sealed class DebugThreadsDebuggerSource : IDebugThreadsSource
{
    private readonly DebuggerViewModel debugger;
    private readonly IUiDispatcher dispatcher;
    private bool pending;

    public DebugThreadsDebuggerSource(DebuggerViewModel debugger, IUiDispatcher dispatcher)
    {
        this.debugger = debugger;
        this.dispatcher = dispatcher;
        debugger.PropertyChanged += DebuggerChanged;
        debugger.Threads.CollectionChanged += ThreadsChanged;
    }

    public bool IsActive => debugger.IsActive;
    public bool IsStopped => debugger.IsStopped;
    public event Action? StateChanged;

    private void DebuggerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DebuggerViewModel.IsActive) || (e.PropertyName == nameof(DebuggerViewModel.IsStopped) && !debugger.IsStopped)) Raise();
    }

    private void ThreadsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset) Raise();
    }

    /// <summary>One notice for the burst of changes a stop makes (the list is cleared, then filled), after all of them.</summary>
    private void Raise()
    {
        if (pending || StateChanged is null) return;
        pending = true;
        dispatcher.Post(() =>
        {
            pending = false;
            StateChanged?.Invoke();
        });
    }

    public async Task<DebugThreadsSnapshot> ReadAsync(int maxThreads, int maxFrames, Action<int, int> progress, CancellationToken cancellationToken)
    {
        var reading = await debugger.ReadAllThreadsAsync(maxThreads, maxFrames, new Reporter(progress), cancellationToken);
        return new(reading.CurrentThreadId, [.. reading.Threads.Select(thread => new DebugThreadsThread(thread.Id, thread.Name,
            [.. thread.Frames.Select(frame => new DebugThreadsFrame(frame.Name, frame.Path, frame.Line))], thread.IsTruncated, thread.Error))], reading.TotalThreads);
    }

    /// <summary>
    /// Selects the thread the way the Debugger pane's thread list does, waits for the pane to read its stack, then selects the
    /// frame, which opens its source. The pane reads the stack a moment after the selection, so this waits for it. A frame
    /// already selected is left as it is, and nothing opens: false says so.
    /// </summary>
    public async Task<bool> SelectFrameAsync(int threadId, int frameIndex, CancellationToken cancellationToken)
    {
        if (!debugger.IsStopped) throw new InvalidOperationException("The program is running. Pause it to choose a thread.");
        var thread = debugger.Threads.FirstOrDefault(candidate => candidate.Id == threadId) ?? throw new InvalidOperationException($"Thread {threadId} is no longer listed by the debugger. Read the threads again.");
        if (!Equals(debugger.SelectedThread, thread))
        {
            // The pane selects the stack's first frame once it has read it; until then nothing is selected.
            debugger.SelectedFrame = null;
            debugger.SelectedThread = thread;
            if (frameIndex < 0) return true;
            for (var clock = Stopwatch.StartNew(); debugger.SelectedFrame is null; await Task.Delay(30, cancellationToken))
            {
                if (!debugger.IsStopped) throw new InvalidOperationException("The program ran on before the thread could be shown.");
                if (clock.Elapsed > TimeSpan.FromSeconds(5)) throw new InvalidOperationException($"The debugger did not show the stack of thread {threadId} in time. Try again.");
            }
            // The pane's first frame was selected, and shown, by the switch.
            if (frameIndex < debugger.Frames.Count && !Equals(debugger.SelectedFrame, debugger.Frames[frameIndex])) debugger.SelectedFrame = debugger.Frames[frameIndex];
            return true;
        }
        if (frameIndex < 0 || frameIndex >= debugger.Frames.Count || Equals(debugger.SelectedFrame, debugger.Frames[frameIndex])) return false;
        debugger.SelectedFrame = debugger.Frames[frameIndex];
        return true;
    }

    /// <summary>Reports at once, on the reading thread, which is the UI thread; <see cref="Progress{T}"/> would post and could show a count after the read finished.</summary>
    private sealed class Reporter(Action<int, int> progress) : IProgress<DebugThreadsProgress>
    {
        public void Report(DebugThreadsProgress value) => progress(value.Reading, value.Total);
    }
}

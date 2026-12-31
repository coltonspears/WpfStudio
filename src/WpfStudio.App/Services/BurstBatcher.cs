using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.App.Services;

/// <summary>
/// Hands items reported one at a time from any thread to the UI thread in batches. The first item of a burst goes at once;
/// the ones that follow within <paramref name="spacing"/> go together. Switching a Git branch or unpacking a folder reports
/// tens of thousands of file changes, and a dispatcher operation for each kept the window from answering for seconds.
/// </summary>
/// <param name="post">Queues work on the UI thread.</param>
/// <param name="apply">Runs on the UI thread with the distinct items, in the order they were first reported.</param>
internal sealed class BurstBatcher<T>(Action<Action> post, Action<IReadOnlyList<T>> apply, TimeSpan spacing)
{
    private readonly Lock _gate = new();
    private List<T> _items = [];
    private HashSet<T> _seen = [];
    private bool _queued;
    private long? _lastBatch;

    public void Add(T item)
    {
        TimeSpan wait;
        lock (_gate)
        {
            if (_seen.Add(item)) _items.Add(item);
            if (_queued) return;
            _queued = true;
            wait = _lastBatch is { } last ? spacing - Stopwatch.GetElapsedTime(last) : TimeSpan.Zero;
        }
        if (wait <= TimeSpan.Zero) post(Drain);
        else PostAfterAsync(wait).Forget();
    }

    private async Task PostAfterAsync(TimeSpan wait)
    {
        await Task.Delay(wait).ConfigureAwait(false);
        post(Drain);
    }

    private void Drain()
    {
        List<T> batch;
        lock (_gate)
        {
            batch = _items;
            _items = [];
            _seen = [];
            _queued = false;
            _lastBatch = Stopwatch.GetTimestamp();
        }
        apply(batch);
    }
}

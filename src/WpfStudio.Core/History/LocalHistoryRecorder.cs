using System.Text;
using System.Threading.Channels;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.History;

/// <summary>
/// Puts versions into a <see cref="LocalHistoryStore"/> one at a time on a background task, so whoever offers a version
/// (a save, a reload, a refactoring) only queues it and never waits for the disk or sees its failure. A failure is
/// reported once, and again only after a write has succeeded in between. Pruning runs on the same queue, every
/// <see cref="PruneEvery"/> versions and whenever <see cref="PruneSoon"/> asks.
/// </summary>
public sealed class LocalHistoryRecorder : IAsyncDisposable
{
    public const int PruneEvery = 100;
    private readonly Channel<Func<CancellationToken, Task>> _queue = Channel.CreateUnbounded<Func<CancellationToken, Task>>(new() { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    // Cancelled when the queue is told to stop: a prune can wait for the next session, the versions queued behind it cannot.
    private readonly CancellationTokenSource _stopPruning = new();
    private readonly Action<Exception> _reportFailure;
    private readonly Task _worker;
    private int _sincePrune;
    private bool _failing;

    public LocalHistoryRecorder(LocalHistoryStore store, Action<Exception> reportFailure)
    {
        Store = store;
        _reportFailure = reportFailure;
        _worker = Task.Run(RunAsync);
    }

    public LocalHistoryStore Store { get; }

    /// <summary>Queues <paramref name="text"/> as the newest version of <paramref name="path"/>, a file in <paramref name="encoding"/> (null: UTF-8 without a byte order mark).</summary>
    public void Record(string path, string text, LocalHistoryReason reason, string? label = null, bool coalesce = false, Encoding? encoding = null)
    {
        if (Store.RelativePath(path) is not { } relative || LocalHistoryRules.IsExcluded(relative)) return;
        Enqueue(async token =>
        {
            await Store.AddAsync(path, text, reason, label, coalesce, token, encoding).ConfigureAwait(false);
            AfterWrite();
        });
    }

    /// <summary>Queues the file's text as it is on disk when the queue reaches it; nothing when it is missing or too large.</summary>
    public void RecordFromDisk(string path, LocalHistoryReason reason, bool coalesce = false)
    {
        if (Store.RelativePath(path) is not { } relative || LocalHistoryRules.IsExcluded(relative)) return;
        Enqueue(async token =>
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > Store.Limits.MaxFileBytes) return;
            byte[] bytes;
            // Shared, as the document store reads: another program may be writing the file at this moment.
            await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous))
            {
                bytes = new byte[stream.Length];
                await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            }
            var (text, encoding) = TextEncoding.Decode(bytes);
            await Store.AddAsync(path, text, reason, coalesce: coalesce, cancellationToken: token, encoding: encoding).ConfigureAwait(false);
            AfterWrite();
        });
    }

    /// <summary>Queues the last text of a file that is gone; nothing when the file still exists once the queue reaches it.</summary>
    public void RecordDeleted(string path, string text, Encoding? encoding = null)
    {
        if (Store.RelativePath(path) is not { } relative || LocalHistoryRules.IsExcluded(relative)) return;
        Enqueue(async token =>
        {
            if (File.Exists(path)) return;
            await Store.AddAsync(path, text, LocalHistoryReason.Deleted, cancellationToken: token, encoding: encoding).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the queue, after everything queued before it, and completes with its result. Its
    /// failure goes to the caller, not to the failure report.
    /// </summary>
    public Task<T> RunAsync<T>(Func<LocalHistoryStore, CancellationToken, Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        // A queue that has stopped never runs it.
        if (!Enqueue(async token =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                done.TrySetResult(await work(Store, token).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled(token);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        })) done.TrySetCanceled();
        return done.Task;
    }

    /// <summary>Queues a label for the whole workspace.</summary>
    public Task<LocalHistoryLabel> AddLabelAsync(string name) => RunAsync((store, token) => store.AddLabelAsync(name, token));

    /// <summary>Queues a pruning pass. Once the queue is told to stop, a pass not yet done is given up, so what is queued behind it is written in time.</summary>
    public void PruneSoon() => Enqueue(async token =>
    {
        _sincePrune = 0;
        if (_stopPruning.IsCancellationRequested) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _stopPruning.Token);
        // Given up between steps, a prune leaves texts behind for the next one, never a version without its text.
        try
        {
            await Store.PruneAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopPruning.IsCancellationRequested && !token.IsCancellationRequested) { }
    });

    /// <summary>Completes when everything queued before the call has been written, or the queue was stopped without writing it.</summary>
    public Task FlushAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.Writer.TryWrite(_ =>
        {
            done.TrySetResult();
            return Task.CompletedTask;
        })) done.TrySetResult();
        return done.Task;
    }

    private void AfterWrite()
    {
        if (++_sincePrune >= PruneEvery) PruneSoon();
    }

    private bool Enqueue(Func<CancellationToken, Task> work) => _queue.Writer.TryWrite(work);

    private async Task RunAsync()
    {
        var token = _stop.Token;
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await work(token).ConfigureAwait(false);
                    _failing = false;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_failing) continue;
                    _failing = true;
                    try
                    {
                        _reportFailure(ex);
                    }
                    catch (Exception) { /* Reporting must not end the queue. */ }
                }
            }
        }
        catch (OperationCanceledException) { }
        // Stopped before the queue was empty: what is left runs with the cancelled token, so each item ends at once and
        // whoever waits on a flush or a queued operation hears back instead of waiting forever.
        while (_queue.Reader.TryRead(out var left))
        {
            try
            {
                await left(token).ConfigureAwait(false);
            }
            catch (Exception) { /* Cancelled on purpose; nothing is written. */ }
        }
    }

    /// <summary>Writes what is queued, waiting at most <paramref name="timeout"/>, then stops.</summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        _queue.Writer.TryComplete();
        await _stopPruning.CancelAsync().ConfigureAwait(false);
        try
        {
            await _worker.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await _stop.CancelAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _worker.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        _stop.Dispose();
        _stopPruning.Dispose();
    }
}

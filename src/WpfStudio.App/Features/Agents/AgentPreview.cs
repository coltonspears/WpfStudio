using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Agents;

/// <summary>A preview process for agents, started when one is needed and stopped once none was for a few minutes.</summary>
internal sealed class AgentPreview(PerfMonitor perf) : IAsyncDisposable
{
    private static readonly TimeSpan IdleStop = TimeSpan.FromMinutes(5);
    private readonly object _gate = new();
    private PreviewClient? _preview;
    private CancellationTokenSource? _idle;
    private int _users;
    private bool _disposed;

    /// <summary>The preview, which runs until as many calls to <see cref="Release"/> as there were to this.</summary>
    public PreviewClient Take()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _idle?.Cancel();
            _users++;
            return _preview ??= new PreviewClient(perf: perf);
        }
    }

    public void Release(PreviewClient preview)
    {
        CancellationTokenSource idle;
        lock (_gate)
        {
            _users--;
            if (_disposed || _users > 0 || !ReferenceEquals(_preview, preview)) return;
            _idle?.Dispose();
            _idle = idle = new CancellationTokenSource();
        }
        StopAfterAsync(preview, idle.Token).Forget();
    }

    private static async Task StopAfterAsync(PreviewClient preview, CancellationToken token)
    {
        try
        {
            await Task.Delay(IdleStop, token).ConfigureAwait(false);
            await preview.StopAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        PreviewClient? preview;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _idle?.Cancel();
            _idle?.Dispose();
            _idle = null;
            preview = _preview;
            _preview = null;
        }
        if (preview is not null) await preview.DisposeAsync().ConfigureAwait(false);
    }
}

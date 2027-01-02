using WpfStudio.Bridge.Performance;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// The open performance recordings, for extensions.
/// </summary>
/// <param name="profiler">The profiler.</param>
/// <param name="ui">The UI thread.</param>
internal sealed class StudioTraces(ISharedTraceProfiler profiler, IUiDispatcher ui) : IPerformanceTraces
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<PerformanceTrace>> ListAsync(CancellationToken cancellationToken = default)
    {
        var traces = await profiler.GetOpenTracesAsync(cancellationToken);

        return [.. traces.Select(trace => new PerformanceTrace(trace.SessionId, trace.ProcessName, trace.StartedAt, TimeSpan.FromMilliseconds(trace.DurationMs)))];
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<HotMethod>> FindHotMethodsAsync(string traceId, int count = 50, CancellationToken cancellationToken = default)
    {
        var spots = await profiler.GetHotSpotsAsync(new TraceHotSpotRequest(traceId, Take: count), cancellationToken);

        return [.. spots.Items.Select(spot => new HotMethod(spot.Method, spot.Module, spot.SelfShare, spot.InclusiveShare, spot.IsUserCode))];
    }

    /// <inheritdoc/>
    public IDisposable Follow(Action changed)
    {
        profiler.Changed += OnChanged;

        return new OnDispose(() => profiler.Changed -= OnChanged);

        void OnChanged(object? sender, TraceChange change)
        {
            if (change.Kind is TraceChangeKind.TraceOpened or TraceChangeKind.TraceClosed or TraceChangeKind.Reset)
            {
                ui.Post(changed);
            }
        }
    }
}

namespace WpfStudio.Bridge.Performance;

/// <summary>
/// The performance recordings that are open in WpfStudio's profiler.
/// </summary>
public interface IPerformanceTraces : IStudioFeature
{
    /// <summary>
    /// Lists them, the latest last.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    Task<IReadOnlyList<PerformanceTrace>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The methods that took the most time themselves, the slowest first.
    /// </summary>
    /// <param name="traceId">The recording's <see cref="PerformanceTrace.Id"/>.</param>
    /// <param name="count">How many methods.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<IReadOnlyList<HotMethod>> FindHotMethodsAsync(string traceId, int count = 50, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls back on the UI thread whenever a recording was opened or closed.
    /// </summary>
    /// <param name="changed">What to do then.</param>
    /// <returns>Ends it when disposed.</returns>
    IDisposable Follow(Action changed);
}

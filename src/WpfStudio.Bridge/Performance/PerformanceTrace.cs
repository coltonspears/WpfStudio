namespace WpfStudio.Bridge.Performance;

/// <summary>
/// A performance recording.
/// </summary>
/// <param name="Id">What identifies it while it is open.</param>
/// <param name="ProcessName">The program that was recorded.</param>
/// <param name="StartedAt">When the recording began.</param>
/// <param name="Duration">How long it took.</param>
public sealed record PerformanceTrace(string Id, string ProcessName, DateTimeOffset StartedAt, TimeSpan Duration);

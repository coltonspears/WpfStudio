namespace Microsoft.VisualStudio.Telemetry;

/// <summary>
/// Shorter ways to report.
/// </summary>
public static class TelemetrySessionExtensions
{
    public static TelemetryEventCorrelation PostUserTask(
        this TelemetrySession session,
        string eventName,
        TelemetryResult result,
        string resultSummary = null,
        TelemetryEventCorrelation[] correlatedWith = null)
    {
        return TelemetryEventCorrelation.Empty;
    }
}

namespace Microsoft.VisualStudio.Telemetry;

/// <summary>
/// Gives extensions the session that they report to.
/// </summary>
public static class TelemetryService
{
    public static TelemetrySession DefaultSession { get; } = new();
}

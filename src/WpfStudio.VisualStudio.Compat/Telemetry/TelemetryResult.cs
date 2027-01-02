namespace Microsoft.VisualStudio.Telemetry;

/// <summary>
/// How an action that is reported ended.
/// </summary>
public enum TelemetryResult
{
    None = 0,
    Success = 1,
    Failure = 2,
    UserFault = 3,
    UserCancel = 4
}

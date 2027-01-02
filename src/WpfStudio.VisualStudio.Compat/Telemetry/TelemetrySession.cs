namespace Microsoft.VisualStudio.Telemetry;

/// <summary>
/// Takes reports about the use of extensions and drops them. WpfStudio never sends any.
/// </summary>
public class TelemetrySession
{
    internal TelemetrySession()
    {
    }

    public bool IsOptedIn => false;

    public void PostEvent(string eventName)
    {
    }

    public void PostEvent(TelemetryEvent telemetryEvent)
    {
    }
}

namespace Microsoft.VisualStudio.Telemetry;

/// <summary>
/// A report about the use of an extension. WpfStudio drops it.
/// </summary>
public class TelemetryEvent
{
    public TelemetryEvent(string eventName)
        : this(eventName, TelemetrySeverity.Normal)
    {
    }

    public TelemetryEvent(string eventName, TelemetrySeverity severity)
    {
        Name = eventName;
        Severity = severity;
    }

    public string Name { get; }

    public TelemetrySeverity Severity { get; set; }

    public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>();

    public bool HasProperties => Properties.Count > 0;

    public bool IsOptOutFriendly { get; set; }

    public TelemetryEventCorrelation Correlation => TelemetryEventCorrelation.Empty;

    public void Correlate(params TelemetryEventCorrelation[] correlations)
    {
    }

    public override string ToString()
    {
        return Name;
    }
}

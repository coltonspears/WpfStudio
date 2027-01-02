using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Takes what Microsoft's parts would report to Microsoft, and drops it.
/// </summary>
[Export(typeof(ILoggingServiceInternal))]
internal sealed class SilentLog : ILoggingServiceInternal
{
    /// <inheritdoc/>
    public void PostEvent(string key, params object[] namesAndProperties)
    {
    }

    /// <inheritdoc/>
    public void PostEvent(string key, IReadOnlyList<object> namesAndProperties)
    {
    }

    /// <inheritdoc/>
    public void PostEvent(TelemetryEventType eventType, string eventName, TelemetryResult result = TelemetryResult.Success, params (string name, object property)[] namesAndProperties)
    {
    }

    /// <inheritdoc/>
    public void PostEvent(TelemetryEventType eventType, string eventName, TelemetryResult result, IReadOnlyList<(string name, object property)> namesAndProperties)
    {
    }

    /// <inheritdoc/>
    public void PostFault(
        string eventName,
        string description,
        Exception exceptionObject,
        string? additionalErrorInfo = null,
        bool? isIncludedInWatsonSample = null,
        object[]? correlations = null)
    {
    }

    /// <inheritdoc/>
    public void AdjustCounter(string key, string name, int delta = 1)
    {
    }

    /// <inheritdoc/>
    public void PostCounters()
    {
    }

    /// <inheritdoc/>
    public object CreateTelemetryOperationEventScope(string eventName, TelemetrySeverity severity, object[] correlations, IDictionary<string, object> startingProperties) => this;

    /// <inheritdoc/>
    public object GetCorrelationFromTelemetryScope(object telemetryScope) => this;

    /// <inheritdoc/>
    public void EndTelemetryScope(object telemetryScope, TelemetryResult result, string? summary = null)
    {
    }
}

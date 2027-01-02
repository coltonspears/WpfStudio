using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Gives extensions their settings by name.
/// </summary>
/// <param name="store">The values.</param>
/// <param name="table">The descriptions.</param>
internal sealed class UnifiedSettingsManager(IUnifiedStore store, ISettingsTable table) : ISettingsManager
{
    /// <inheritdoc/>
    public ISettingsReader GetReader() => new UnifiedReader(store, table);

    /// <inheritdoc/>
    public ISettingsWriter GetWriter(string callerName) => GetWriter(callerName, Guid.Empty);

    /// <inheritdoc/>
    public ISettingsWriter GetWriter(string callerName, Guid eventSource) => new UnifiedWriter(store, table, eventSource);
}

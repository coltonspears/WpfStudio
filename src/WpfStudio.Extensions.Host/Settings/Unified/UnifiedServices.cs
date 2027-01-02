using Microsoft.VisualStudio.Utilities.UnifiedSettings;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// The service with settings by name.
/// </summary>
/// <param name="store">The values.</param>
/// <param name="table">The descriptions.</param>
internal sealed class UnifiedServices(IUnifiedStore store, ISettingsTable table) : IServiceSource
{
    /// <inheritdoc/>
    public IEnumerable<ProvidedService> Services => [new([typeof(IUnifiedSettingsKey), typeof(ISettingsManager)], () => new UnifiedSettingsManager(store, table))];
}

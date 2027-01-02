using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Keeps the values of settings that have a name among all settings.
/// </summary>
internal interface IUnifiedStore
{
    /// <summary>
    /// The value that somebody has given a setting.
    /// </summary>
    /// <param name="moniker">The setting's name.</param>
    /// <returns>The value as JSON. Null if nobody has.</returns>
    string? Find(string moniker);

    /// <summary>
    /// Keeps values, and tells everybody who listens to one of them.
    /// </summary>
    /// <param name="values">The values as JSON by the names of their settings.</param>
    /// <param name="source">Who has changed them.</param>
    void Save(IReadOnlyDictionary<string, string> values, Guid source);

    /// <summary>
    /// Listens to changes.
    /// </summary>
    /// <param name="handler">What to call.</param>
    /// <param name="patterns">The names of settings. One that ends in * stands for all that begin with the rest.</param>
    /// <returns>Ends it.</returns>
    IDisposable Listen(Action<SettingsUpdate> handler, IReadOnlyList<string> patterns);
}

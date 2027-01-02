using System.Collections.Concurrent;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Collects the settings that extensions describe.
/// </summary>
internal sealed class SettingsTable : ISettingsTable, IExtensionListener
{
    private readonly ConcurrentDictionary<string, DeclaredSetting> _settings = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        foreach (var setting in extension.Settings.SelectMany(category => category.Settings))
        {
            _settings[setting.Id] = setting;
        }
    }

    /// <inheritdoc/>
    public DeclaredSetting? Find(string moniker) => _settings.GetValueOrDefault(moniker);
}

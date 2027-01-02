using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// The settings that extensions describe in files.
/// </summary>
internal interface ISettingsTable
{
    /// <summary>
    /// Finds the description of a setting.
    /// </summary>
    /// <param name="moniker">The setting's name.</param>
    /// <returns>Null if no extension has described it.</returns>
    DeclaredSetting? Find(string moniker);
}

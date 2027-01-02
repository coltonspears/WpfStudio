using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Finds the settings of extensions for those that ask through the older interface.
/// </summary>
/// <param name="settings">The settings.</param>
public sealed class SettingsManagerService(SettingsManager settings) : IVsSettingsManager
{
    /// <inheritdoc/>
    public int GetApplicationDataFolder(uint folder, out string folderPath)
    {
        folderPath = settings.GetApplicationDataFolder((ApplicationDataFolder)folder);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetReadOnlySettingsStore(uint scope, out IVsSettingsStore store)
    {
        store = new SettingsStoreService(settings.GetWritableSettingsStore((SettingsScope)scope));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetWritableSettingsStore(uint scope, out IVsWritableSettingsStore writableStore)
    {
        writableStore = new SettingsStoreService(settings.GetWritableSettingsStore((SettingsScope)scope));

        return VSConstants.S_OK;
    }
}

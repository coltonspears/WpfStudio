using Microsoft.VisualStudio.Settings;

namespace Microsoft.VisualStudio.Shell.Settings;

/// <summary>
/// Finds the stores that keep the settings of the running IDE.
/// </summary>
public sealed class ShellSettingsManager : SettingsManager
{
    public ShellSettingsManager(IServiceProvider serviceProvider)
    {
    }

    public override SettingsStore GetReadOnlySettingsStore(SettingsScope scope)
    {
        return Current.GetReadOnlySettingsStore(scope);
    }

    public override WritableSettingsStore GetWritableSettingsStore(SettingsScope scope)
    {
        return Current.GetWritableSettingsStore(scope);
    }

    public override string GetApplicationDataFolder(ApplicationDataFolder folder)
    {
        return Current.GetApplicationDataFolder(folder);
    }
}

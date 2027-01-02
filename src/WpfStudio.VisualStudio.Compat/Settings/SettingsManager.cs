namespace Microsoft.VisualStudio.Settings;

/// <summary>
/// Finds the stores that keep the settings.
/// </summary>
public abstract class SettingsManager
{
    internal static SettingsManager Current { get; set; }

    public abstract SettingsStore GetReadOnlySettingsStore(SettingsScope scope);

    public abstract WritableSettingsStore GetWritableSettingsStore(SettingsScope scope);

    public abstract string GetApplicationDataFolder(ApplicationDataFolder folder);
}

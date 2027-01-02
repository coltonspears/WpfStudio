namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Loads and saves the settings of an options page.
/// </summary>
public interface IProfileManager
{
    void LoadSettingsFromStorage();

    void SaveSettingsToStorage();

    void ResetSettings();
}

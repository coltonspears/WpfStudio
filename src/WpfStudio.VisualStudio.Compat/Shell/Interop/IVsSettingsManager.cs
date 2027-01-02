namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Stores settings of the user.
/// </summary>
public interface IVsSettingsManager
{
    int GetApplicationDataFolder(uint folder, out string folderPath);

    int GetReadOnlySettingsStore(uint scope, out IVsSettingsStore store);

    int GetWritableSettingsStore(uint scope, out IVsWritableSettingsStore writableStore);
}

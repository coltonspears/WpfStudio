using System.IO;
using Microsoft.VisualStudio.Settings;

namespace WpfStudio.Extensions.Host.Settings;

/// <summary>
/// Finds the stores in which extensions keep their settings. WpfStudio has one for all scopes.
/// </summary>
/// <param name="folder">The folder for the data of extensions.</param>
public sealed class FileSettingsManager(string folder) : SettingsManager
{
    private readonly FileSettingsStore _store = new(new SettingsFile(Path.Combine(folder, "settings.json")));

    private string Root { get; } = folder;

    /// <inheritdoc/>
    public override SettingsStore GetReadOnlySettingsStore(SettingsScope scope) => _store;

    /// <inheritdoc/>
    public override WritableSettingsStore GetWritableSettingsStore(SettingsScope scope) => _store;

    /// <inheritdoc/>
    public override string GetApplicationDataFolder(ApplicationDataFolder folder)
    {
        var path = folder == ApplicationDataFolder.Documents
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Root;
        Directory.CreateDirectory(path);

        return path;
    }
}

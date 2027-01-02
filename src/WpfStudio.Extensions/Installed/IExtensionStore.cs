namespace WpfStudio.Extensions.Installed;

/// <summary>
/// The extensions on this computer.
/// </summary>
public interface IExtensionStore
{
    /// <summary>
    /// The folder that holds them.
    /// </summary>
    string Root { get; }

    /// <summary>
    /// What is installed, by name. Extensions that leave at the next start are among them.
    /// </summary>
    IReadOnlyList<InstalledExtension> Extensions { get; }

    /// <summary>
    /// Reads what is installed and finishes what the last session left: folders of removed and replaced extensions go away.
    /// Called once, before any extension is loaded.
    /// </summary>
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs a package file, in place of another version of the same extension.
    /// </summary>
    Task<InstallResult> InstallAsync(string package, InstallOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a change to an installed extension, such as turning it off.
    /// </summary>
    Task UpdateAsync(InstalledExtension extension, CancellationToken cancellationToken = default);

    /// <summary>
    /// What an installed extension contributes, or null when its files are gone.
    /// </summary>
    Task<ExtensionIndex?> ReadIndexAsync(InstalledExtension extension, CancellationToken cancellationToken = default);

    /// <summary>
    /// The full path of an extension's folder.
    /// </summary>
    string FolderOf(InstalledExtension extension);

    /// <summary>
    /// The full path of the package an extension was installed from, which is kept beside its folder.
    /// </summary>
    string PackageOf(InstalledExtension extension);
}

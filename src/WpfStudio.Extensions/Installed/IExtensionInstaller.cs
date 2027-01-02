using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Brings packages to this computer. Nothing is installed before the user has seen the review.
/// </summary>
public interface IExtensionInstaller
{
    /// <summary>
    /// Fetches a package from a gallery and looks into it.
    /// </summary>
    /// <exception cref="GalleryException">The package can't be fetched.</exception>
    /// <exception cref="Packages.InvalidVsixException">The file fetched isn't a usable package.</exception>
    Task<PackageReview> DownloadAsync(GalleryOffer offer, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks into a package file.
    /// </summary>
    /// <exception cref="Packages.InvalidVsixException">The file isn't a usable package.</exception>
    Task<PackageReview> OpenAsync(string file, CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs a package after the user agreed.
    /// </summary>
    Task<InstallResult> InstallAsync(PackageReview review, CancellationToken cancellationToken = default);

    /// <summary>
    /// Judges an installed extension again when WpfStudio has changed since the last time. It changes nothing on disk.
    /// </summary>
    /// <returns>The extension with the newer verdict, or null when there is none.</returns>
    Task<InstalledExtension?> CheckAgainAsync(InstalledExtension extension, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets a package that the user decided against. A downloaded file is deleted.
    /// </summary>
    void Discard(PackageReview review);
}

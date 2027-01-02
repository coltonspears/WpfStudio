namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// A place that offers extensions.
/// </summary>
public interface IExtensionGallery
{
    /// <summary>
    /// The gallery's name.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The gallery's own page.
    /// </summary>
    Uri Address { get; }

    /// <summary>
    /// Every extension it offers that WpfStudio may install.
    /// </summary>
    /// <exception cref="GalleryException">The gallery can't be reached or read.</exception>
    Task<IReadOnlyList<GalleryExtension>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// More about one extension, or null when the gallery offers no more than its list.
    /// </summary>
    /// <exception cref="GalleryException">The gallery can't be reached or read.</exception>
    Task<GalleryDetails?> GetDetailsAsync(GalleryExtension extension, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes an extension's package to a stream.
    /// </summary>
    /// <param name="extension">The extension.</param>
    /// <param name="destination">Where the package goes.</param>
    /// <param name="progress">Hears how much has arrived, from 0 to 1, when the gallery says how large the package is.</param>
    /// <param name="cancellationToken">Stops the download.</param>
    /// <exception cref="GalleryException">The package can't be fetched or is too large.</exception>
    Task DownloadAsync(GalleryExtension extension, Stream destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}

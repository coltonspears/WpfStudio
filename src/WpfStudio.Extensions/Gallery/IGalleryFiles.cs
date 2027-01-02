namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// Reads the small files that belong to the extensions of a gallery: their icons, their readmes and the pictures in those.
/// </summary>
public interface IGalleryFiles
{
    /// <summary>
    /// The content of a file.
    /// </summary>
    /// <exception cref="GalleryException">The file can't be reached or is too large.</exception>
    Task<byte[]> ReadAsync(Uri address, CancellationToken cancellationToken = default);
}

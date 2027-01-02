using System.Windows.Media;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// The icons and screenshots of extensions. One that is missing or can't be read is null or left out, because nobody
/// needs a picture to go on.
/// </summary>
public interface IExtensionPictures
{
    /// <summary>
    /// The icon that a gallery shows for an extension.
    /// </summary>
    Task<ImageSource?> ReadIconAsync(GalleryExtension extension, CancellationToken cancellationToken = default);

    /// <summary>
    /// The icon in a package file.
    /// </summary>
    /// <param name="package">The package's file.</param>
    /// <param name="icon">The icon's path in the package, as its manifest gives it.</param>
    /// <param name="cancellationToken">Ends it early.</param>
    Task<ImageSource?> ReadIconAsync(string package, string icon, CancellationToken cancellationToken = default);

    /// <summary>
    /// The screenshots in an extension's readme, one after another as they arrive.
    /// </summary>
    IAsyncEnumerable<ImageSource> ReadScreenshotsAsync(Uri readme, CancellationToken cancellationToken = default);
}

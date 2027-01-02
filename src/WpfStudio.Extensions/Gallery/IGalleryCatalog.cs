namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// The galleries WpfStudio looks in.
/// </summary>
public interface IGalleryCatalog
{
    /// <summary>
    /// Every gallery, the built-in one first.
    /// </summary>
    IReadOnlyList<IExtensionGallery> Galleries { get; }

    /// <summary>
    /// The galleries the user added.
    /// </summary>
    IReadOnlyList<GallerySource> Added { get; }

    /// <summary>
    /// Reads the galleries the user added.
    /// </summary>
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// What all galleries offer. One that can't be reached doesn't keep the others from answering.
    /// </summary>
    Task<GalleryListing> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a gallery and saves it. Returns why it can't be added, or an empty text when it was.
    /// </summary>
    Task<string> AddAsync(GallerySource source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a gallery that the user added.
    /// </summary>
    Task RemoveAsync(GallerySource source, CancellationToken cancellationToken = default);
}

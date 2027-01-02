namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// An extension as a gallery lists it.
/// </summary>
/// <param name="Id">The extension's identifier.</param>
/// <param name="Name">Its name.</param>
/// <param name="Author">Its publisher.</param>
/// <param name="Version">The version offered.</param>
/// <param name="Download">Where its package is.</param>
public sealed record GalleryExtension(string Id, string Name, string Author, string Version, Uri Download)
{
    /// <summary>
    /// What it does.
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// The search words of its publisher.
    /// </summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Its icon, when it has one.
    /// </summary>
    public Uri? Icon { get; init; }

    /// <summary>
    /// Its page in the gallery.
    /// </summary>
    public Uri? Page { get; init; }

    /// <summary>
    /// When this version was published.
    /// </summary>
    public DateTimeOffset? Published { get; init; }
}

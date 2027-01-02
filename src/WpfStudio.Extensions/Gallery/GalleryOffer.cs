namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// An extension with the gallery that offers it.
/// </summary>
/// <param name="Gallery">The gallery.</param>
/// <param name="Extension">The extension.</param>
public sealed record GalleryOffer(IExtensionGallery Gallery, GalleryExtension Extension);

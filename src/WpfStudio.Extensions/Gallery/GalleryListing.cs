namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// What all galleries together offer.
/// </summary>
/// <param name="Offers">The extensions, the newest first.</param>
/// <param name="Problems">Why a gallery's extensions are missing, in words for the user.</param>
public sealed record GalleryListing(IReadOnlyList<GalleryOffer> Offers, IReadOnlyList<string> Problems);

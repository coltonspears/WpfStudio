using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// An extension that another one brings along or needs, and where it can come from.
/// </summary>
/// <param name="Companion">The extension.</param>
/// <param name="Offer">Where a gallery offers it. Null when none does.</param>
/// <param name="InstalledVersion">The version on this computer. Empty when there is none.</param>
public sealed record CompanionRow(Companion Companion, GalleryOffer? Offer, string InstalledVersion)
{
    /// <summary>
    /// Whether it can be fetched and isn't here yet.
    /// </summary>
    public bool CanDownload => Offer is not null && InstalledVersion.Length == 0;

    /// <summary>
    /// Where it stands, in words.
    /// </summary>
    public string State => this switch
    {
        { InstalledVersion.Length: > 0 } => $"Installed {InstalledVersion}",
        { Offer: { } offer }             => $"{offer.Extension.Author} · {offer.Extension.Version} · {offer.Gallery.Name}",
        _                                => "No gallery offers it. Its publisher may have a .vsix file to install under Installed."
    };
}

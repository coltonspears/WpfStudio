using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// What a gallery tells about one extension besides what its list shows.
/// </summary>
/// <param name="License">The text of its licence, or an address. Empty when its publisher gave none.</param>
/// <param name="Targets">The products it is made for.</param>
/// <param name="Repository">The address of its source, when it is public.</param>
public sealed record GalleryDetails(string License, IReadOnlyList<VsixInstallationTarget> Targets, Uri? Repository)
{
    /// <summary>
    /// The products it is made for, as the gallery writes them for people, such as "VS 2026".
    /// </summary>
    public IReadOnlyList<string> TargetNames { get; init; } = [];

    /// <summary>
    /// How large its package is, as the gallery writes it, such as "27 KB". Empty when it doesn't say.
    /// </summary>
    public string PackageSize { get; init; } = "";

    /// <summary>
    /// Its readme in Markdown, when it has one.
    /// </summary>
    public Uri? Readme { get; init; }

    /// <summary>
    /// Where problems with it are reported.
    /// </summary>
    public Uri? Issues { get; init; }

    /// <summary>
    /// What changed in its versions.
    /// </summary>
    public Uri? ReleaseNotes { get; init; }
}

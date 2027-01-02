namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// The picture of something that is added, such as a command: a part of an image file, one of WpfStudio's own icons, or the icon of a file.
/// </summary>
public sealed record ContributedIcon
{
    /// <summary>
    /// The bytes of a PNG or BMP file, or empty when <see cref="Glyph"/> names an icon.
    /// </summary>
    public IReadOnlyList<byte> Image { get; init; } = [];

    /// <summary>
    /// Where the icon starts in the image.
    /// </summary>
    public int Left { get; init; }

    /// <summary>
    /// The icon's width, or 0 for the whole image.
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// The icon's height, or 0 for the whole image.
    /// </summary>
    public int Height { get; init; }

    /// <summary>
    /// The name of one of WpfStudio's icons, or empty.
    /// </summary>
    public string Glyph { get; init; } = "";

    /// <summary>
    /// The name of a file, or only its ending, whose icon in Solution Explorer this is. Empty for another picture.
    /// </summary>
    public string FileName { get; init; } = "";
}

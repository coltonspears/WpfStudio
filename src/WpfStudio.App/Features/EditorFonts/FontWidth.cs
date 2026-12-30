namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Whether the characters of a font line up in columns.
/// </summary>
public enum FontWidth
{
    /// <summary>
    /// The font is not installed, or the installed fonts have not been read yet.
    /// </summary>
    Unknown,

    /// <summary>
    /// Every character is as wide as every other, as code expects.
    /// </summary>
    Fixed,

    /// <summary>
    /// An i takes less room than a W.
    /// </summary>
    Proportional,
}

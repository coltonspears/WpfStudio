using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Turns the pictures that extensions name into those that WpfStudio has.
/// </summary>
internal static class EntryPictures
{
    /// <summary>
    /// The picture for a name. Null when WpfStudio has none that fits.
    /// </summary>
    /// <param name="moniker">The name.</param>
    public static ContributedIcon? Of(ImageMoniker moniker)
    {
        if (OwnImages.FileOf(moniker) is { Length: > 0 } file)
        {
            return new ContributedIcon { FileName = file };
        }

        return OwnImages.GlyphOf(moniker) is { Length: > 0 } glyph ? new ContributedIcon { Glyph = glyph } : null;
    }
}

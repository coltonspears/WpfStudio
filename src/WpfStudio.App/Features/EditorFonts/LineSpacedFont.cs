using System.Windows.Media;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Gives a font another height of line. The editor takes the height of its lines from the font, so this is what makes them stand
/// further apart, with the text in the middle of the room it gains.
/// </summary>
internal static class LineSpacedFont
{
    /// <summary>
    /// The height a font asks for itself.
    /// </summary>
    public const int Unchanged = 100;

    /// <summary>
    /// The font with lines of <paramref name="percent"/> of its own height; the font itself at 100.
    /// </summary>
    public static FontFamily Create(FontFamily font, int percent)
    {
        if (percent == Unchanged)
        {
            return font;
        }

        var height = font.LineSpacing * percent / Unchanged;

        return new FontFamily
        {
            LineSpacing = height,
            Baseline = font.Baseline + (height - font.LineSpacing) / 2,
            FamilyMaps = { new FontFamilyMap { Target = font.Source } },
        };
    }
}

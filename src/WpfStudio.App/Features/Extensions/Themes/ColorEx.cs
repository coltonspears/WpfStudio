using System.Windows.Media;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// Works out colors from others.
/// </summary>
internal static class ColorEx
{
    /// <summary>
    /// The color partway to another one.
    /// </summary>
    /// <param name="color">The color to start from.</param>
    /// <param name="other">The color to go to.</param>
    /// <param name="share">How far to go, from 0 to 1.</param>
    public static Color Toward(this Color color, Color other, double share) => Color.FromArgb(
        Part(color.A, other.A, share),
        Part(color.R, other.R, share),
        Part(color.G, other.G, share),
        Part(color.B, other.B, share));

    /// <summary>
    /// What is seen when a color that lets something through lies over another one.
    /// </summary>
    /// <param name="color">The color on top.</param>
    /// <param name="background">The color below.</param>
    public static Color Over(this Color color, Color background) =>
        background.Toward(Color.FromRgb(color.R, color.G, color.B), color.A / 255.0) with { A = 255 };

    /// <summary>
    /// How well text in a color can be read on another one: from 1, not at all, to 21, as black on white.
    /// </summary>
    /// <param name="color">One color.</param>
    /// <param name="other">The other one.</param>
    public static double ContrastWith(this Color color, Color other)
    {
        var first = Brightness(color);
        var second = Brightness(other);

        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static byte Part(byte from, byte to, double share) => (byte)Math.Round(from + ((to - from) * share));

    // The relative luminance of the Web Content Accessibility Guidelines.
    private static double Brightness(Color color) => (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    private static double Linear(byte part)
    {
        var value = part / 255.0;

        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}

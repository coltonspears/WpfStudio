using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text.Formatting;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// Gives a piece of text on the screen a look.
/// </summary>
internal static class LookPainter
{
    /// <summary>
    /// Changes what the look says, and leaves everything else as it is.
    /// </summary>
    /// <param name="look">The look.</param>
    /// <param name="text">The piece of text.</param>
    public static void Paint(TextFormattingRunProperties look, VisualLineElementTextRunProperties text)
    {
        if (!look.ForegroundBrushEmpty || !look.ForegroundOpacityEmpty)
        {
            text.SetForegroundBrush(Fade(look.ForegroundBrushEmpty ? text.ForegroundBrush : look.ForegroundBrush, look.ForegroundOpacity));
        }

        if (!look.BackgroundBrushEmpty)
        {
            text.SetBackgroundBrush(Fade(look.BackgroundBrush, look.BackgroundOpacity));
        }

        if (!look.TypefaceEmpty || !look.BoldEmpty || !look.ItalicEmpty)
        {
            text.SetTypeface(TypefaceOf(look, look.TypefaceEmpty ? text.Typeface : look.Typeface));
        }

        if (!look.FontRenderingEmSizeEmpty)
        {
            text.SetFontRenderingEmSize(look.FontRenderingEmSize);
        }

        if (!look.TextDecorationsEmpty)
        {
            text.SetTextDecorations(look.TextDecorations);
        }

        if (!look.TextEffectsEmpty)
        {
            text.SetTextEffects(look.TextEffects);
        }
    }

    private static Typeface TypefaceOf(TextFormattingRunProperties look, Typeface font)
    {
        var weight = look.BoldEmpty ? font.Weight : look.Bold ? FontWeights.Bold : FontWeights.Normal;
        var style = look.ItalicEmpty ? font.Style : look.Italic ? FontStyles.Italic : FontStyles.Normal;

        return new Typeface(font.FontFamily, style, weight, font.Stretch);
    }

    private static Brush Fade(Brush brush, double opacity)
    {
        if (opacity >= 1)
        {
            return brush;
        }

        var faded = brush.Clone();
        faded.Opacity = opacity;
        faded.Freeze();

        return faded;
    }
}

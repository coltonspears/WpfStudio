using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace Microsoft.VisualStudio.Text.Formatting;

/// <summary>
/// The look of a piece of text. What is empty is taken over from other looks. An instance never changes, each setting gives a new one.
/// </summary>
[Serializable]
public sealed class TextFormattingRunProperties : TextRunProperties
{
    private readonly Look _look;

    private TextFormattingRunProperties(Look look) => _look = look;

    /// <summary>
    /// The colour of the text.
    /// </summary>
    public override Brush ForegroundBrush => _look.ForegroundBrush ?? Brushes.Black;

    /// <summary>
    /// The colour behind the text.
    /// </summary>
    public override Brush BackgroundBrush => _look.BackgroundBrush ?? Brushes.Transparent;

    /// <summary>
    /// The font.
    /// </summary>
    public override Typeface Typeface => _look.Typeface ?? new Typeface("Consolas");

    /// <summary>
    /// The size of the text.
    /// </summary>
    public override double FontRenderingEmSize => _look.FontRenderingEmSize ?? 12;

    /// <summary>
    /// The size that the font is hinted for.
    /// </summary>
    public override double FontHintingEmSize => _look.FontHintingEmSize ?? FontRenderingEmSize;

    /// <summary>
    /// The lines under or through the text.
    /// </summary>
    public override TextDecorationCollection TextDecorations => _look.TextDecorations ?? [];

    /// <summary>
    /// The effects on the text.
    /// </summary>
    public override TextEffectCollection TextEffects => _look.TextEffects ?? [];

    /// <summary>
    /// The language of the text.
    /// </summary>
    public override CultureInfo CultureInfo => _look.CultureInfo ?? CultureInfo.CurrentCulture;

    /// <summary>
    /// The text is bold.
    /// </summary>
    public bool Bold => _look.Bold ?? false;

    /// <summary>
    /// The text is italic.
    /// </summary>
    public bool Italic => _look.Italic ?? false;

    /// <summary>
    /// How much the text covers what is behind it.
    /// </summary>
    public double ForegroundOpacity => _look.ForegroundOpacity ?? 1;

    /// <summary>
    /// How much the background covers what is behind it.
    /// </summary>
    public double BackgroundOpacity => _look.BackgroundOpacity ?? 1;

    /// <summary>
    /// Nothing is set for the colour of the text.
    /// </summary>
    public bool ForegroundBrushEmpty => _look.ForegroundBrush is null;

    /// <summary>
    /// Nothing is set for the colour behind the text.
    /// </summary>
    public bool BackgroundBrushEmpty => _look.BackgroundBrush is null;

    /// <summary>
    /// Nothing is set for the font.
    /// </summary>
    public bool TypefaceEmpty => _look.Typeface is null;

    /// <summary>
    /// Nothing is set for the size of the text.
    /// </summary>
    public bool FontRenderingEmSizeEmpty => _look.FontRenderingEmSize is null;

    /// <summary>
    /// Nothing is set for the size that the font is hinted for.
    /// </summary>
    public bool FontHintingEmSizeEmpty => _look.FontHintingEmSize is null;

    /// <summary>
    /// Nothing is set for the lines under or through the text.
    /// </summary>
    public bool TextDecorationsEmpty => _look.TextDecorations is null;

    /// <summary>
    /// Nothing is set for the effects on the text.
    /// </summary>
    public bool TextEffectsEmpty => _look.TextEffects is null;

    /// <summary>
    /// Nothing is set for the language of the text.
    /// </summary>
    public bool CultureInfoEmpty => _look.CultureInfo is null;

    /// <summary>
    /// Nothing is set for whether the text is bold.
    /// </summary>
    public bool BoldEmpty => _look.Bold is null;

    /// <summary>
    /// Nothing is set for whether the text is italic.
    /// </summary>
    public bool ItalicEmpty => _look.Italic is null;

    /// <summary>
    /// Nothing is set for how much the text covers what is behind it.
    /// </summary>
    public bool ForegroundOpacityEmpty => _look.ForegroundOpacity is null;

    /// <summary>
    /// Nothing is set for how much the background covers what is behind it.
    /// </summary>
    public bool BackgroundOpacityEmpty => _look.BackgroundOpacity is null;

    /// <summary>
    /// A look for which nothing is set.
    /// </summary>
    public static TextFormattingRunProperties CreateTextFormattingRunProperties() => new(new Look());

    /// <summary>
    /// A look with a font and a colour.
    /// </summary>
    public static TextFormattingRunProperties CreateTextFormattingRunProperties(Typeface typeface, double size, Color foreground) =>
        new(new Look
        {
            Typeface = typeface,
            FontRenderingEmSize = size,
            ForegroundBrush = BrushOf(foreground),
        });

    /// <summary>
    /// A look for which several things are set.
    /// </summary>
    public static TextFormattingRunProperties CreateTextFormattingRunProperties(
        Brush foreground,
        Brush background,
        Typeface typeface,
        double? size,
        double? hintingSize,
        TextDecorationCollection textDecorations,
        TextEffectCollection textEffects,
        CultureInfo cultureInfo) =>
        new(new Look
        {
            ForegroundBrush = foreground,
            BackgroundBrush = background,
            Typeface = typeface,
            FontRenderingEmSize = size,
            FontHintingEmSize = hintingSize,
            TextDecorations = textDecorations,
            TextEffects = textEffects,
            CultureInfo = cultureInfo,
        });

    /// <summary>
    /// The same look with another setting for the colour of the text.
    /// </summary>
    public TextFormattingRunProperties SetForegroundBrush(Brush brush) => new(_look with { ForegroundBrush = brush });

    /// <summary>
    /// The same look with nothing set for the colour of the text.
    /// </summary>
    public TextFormattingRunProperties ClearForegroundBrush() => new(_look with { ForegroundBrush = null });

    /// <summary>
    /// The same look with another setting for the colour behind the text.
    /// </summary>
    public TextFormattingRunProperties SetBackgroundBrush(Brush brush) => new(_look with { BackgroundBrush = brush });

    /// <summary>
    /// The same look with nothing set for the colour behind the text.
    /// </summary>
    public TextFormattingRunProperties ClearBackgroundBrush() => new(_look with { BackgroundBrush = null });

    /// <summary>
    /// The same look with another setting for the font.
    /// </summary>
    public TextFormattingRunProperties SetTypeface(Typeface typeface) => new(_look with { Typeface = typeface });

    /// <summary>
    /// The same look with nothing set for the font.
    /// </summary>
    public TextFormattingRunProperties ClearTypeface() => new(_look with { Typeface = null });

    /// <summary>
    /// The same look with another setting for the size of the text.
    /// </summary>
    public TextFormattingRunProperties SetFontRenderingEmSize(double renderingSize) => new(_look with { FontRenderingEmSize = renderingSize });

    /// <summary>
    /// The same look with nothing set for the size of the text.
    /// </summary>
    public TextFormattingRunProperties ClearFontRenderingEmSize() => new(_look with { FontRenderingEmSize = null });

    /// <summary>
    /// The same look with another setting for the size that the font is hinted for.
    /// </summary>
    public TextFormattingRunProperties SetFontHintingEmSize(double hintingSize) => new(_look with { FontHintingEmSize = hintingSize });

    /// <summary>
    /// The same look with nothing set for the size that the font is hinted for.
    /// </summary>
    public TextFormattingRunProperties ClearFontHintingEmSize() => new(_look with { FontHintingEmSize = null });

    /// <summary>
    /// The same look with another setting for the lines under or through the text.
    /// </summary>
    public TextFormattingRunProperties SetTextDecorations(TextDecorationCollection textDecorations) => new(_look with { TextDecorations = textDecorations });

    /// <summary>
    /// The same look with nothing set for the lines under or through the text.
    /// </summary>
    public TextFormattingRunProperties ClearTextDecorations() => new(_look with { TextDecorations = null });

    /// <summary>
    /// The same look with another setting for the effects on the text.
    /// </summary>
    public TextFormattingRunProperties SetTextEffects(TextEffectCollection textEffects) => new(_look with { TextEffects = textEffects });

    /// <summary>
    /// The same look with nothing set for the effects on the text.
    /// </summary>
    public TextFormattingRunProperties ClearTextEffects() => new(_look with { TextEffects = null });

    /// <summary>
    /// The same look with another setting for the language of the text.
    /// </summary>
    public TextFormattingRunProperties SetCultureInfo(CultureInfo cultureInfo) => new(_look with { CultureInfo = cultureInfo });

    /// <summary>
    /// The same look with nothing set for the language of the text.
    /// </summary>
    public TextFormattingRunProperties ClearCultureInfo() => new(_look with { CultureInfo = null });

    /// <summary>
    /// The same look, but bold or not.
    /// </summary>
    public TextFormattingRunProperties SetBold(bool isBold) => new(_look with { Bold = isBold });

    /// <summary>
    /// The same look with nothing set for whether the text is bold.
    /// </summary>
    public TextFormattingRunProperties ClearBold() => new(_look with { Bold = null });

    /// <summary>
    /// The same look, but italic or not.
    /// </summary>
    public TextFormattingRunProperties SetItalic(bool isItalic) => new(_look with { Italic = isItalic });

    /// <summary>
    /// The same look with nothing set for whether the text is italic.
    /// </summary>
    public TextFormattingRunProperties ClearItalic() => new(_look with { Italic = null });

    /// <summary>
    /// The same look with another setting for how much the text covers what is behind it.
    /// </summary>
    public TextFormattingRunProperties SetForegroundOpacity(double opacity) => new(_look with { ForegroundOpacity = opacity });

    /// <summary>
    /// The same look with nothing set for how much the text covers what is behind it.
    /// </summary>
    public TextFormattingRunProperties ClearForegroundOpacity() => new(_look with { ForegroundOpacity = null });

    /// <summary>
    /// The same look with another setting for how much the background covers what is behind it.
    /// </summary>
    public TextFormattingRunProperties SetBackgroundOpacity(double opacity) => new(_look with { BackgroundOpacity = opacity });

    /// <summary>
    /// The same look with nothing set for how much the background covers what is behind it.
    /// </summary>
    public TextFormattingRunProperties ClearBackgroundOpacity() => new(_look with { BackgroundOpacity = null });

    /// <summary>
    /// The same look with another colour of the text.
    /// </summary>
    public TextFormattingRunProperties SetForeground(Color foreground) => SetForegroundBrush(BrushOf(foreground));

    /// <summary>
    /// The same look with another colour behind the text.
    /// </summary>
    public TextFormattingRunProperties SetBackground(Color background) => SetBackgroundBrush(BrushOf(background));

    /// <summary>
    /// The colour of the text is the same as this one.
    /// </summary>
    public bool ForegroundBrushSame(Brush brush) => Same(_look.ForegroundBrush, brush);

    /// <summary>
    /// The colour behind the text is the same as this one.
    /// </summary>
    public bool BackgroundBrushSame(Brush brush) => Same(_look.BackgroundBrush, brush);

    /// <summary>
    /// Both have the same font and size.
    /// </summary>
    public bool SameSize(TextFormattingRunProperties other) =>
        other is not null
        && Equals(_look.Typeface, other._look.Typeface)
        && _look.FontRenderingEmSize == other._look.FontRenderingEmSize
        && _look.FontHintingEmSize == other._look.FontHintingEmSize;

    /// <summary>
    /// Lays this look over another one, which shows wherever this one says nothing.
    /// </summary>
    /// <param name="below">The other look.</param>
    internal TextFormattingRunProperties Over(TextFormattingRunProperties below) =>
        new(new Look
        {
            ForegroundBrush = _look.ForegroundBrush ?? below._look.ForegroundBrush,
            BackgroundBrush = _look.BackgroundBrush ?? below._look.BackgroundBrush,
            Typeface = _look.Typeface ?? below._look.Typeface,
            FontRenderingEmSize = _look.FontRenderingEmSize ?? below._look.FontRenderingEmSize,
            FontHintingEmSize = _look.FontHintingEmSize ?? below._look.FontHintingEmSize,
            TextDecorations = _look.TextDecorations ?? below._look.TextDecorations,
            TextEffects = _look.TextEffects ?? below._look.TextEffects,
            CultureInfo = _look.CultureInfo ?? below._look.CultureInfo,
            Bold = _look.Bold ?? below._look.Bold,
            Italic = _look.Italic ?? below._look.Italic,
            ForegroundOpacity = _look.ForegroundOpacity ?? below._look.ForegroundOpacity,
            BackgroundOpacity = _look.BackgroundOpacity ?? below._look.BackgroundOpacity,
        });

    /// <inheritdoc/>
    public override bool Equals(object obj) => obj is TextFormattingRunProperties other && _look == other._look;

    /// <inheritdoc/>
    public override int GetHashCode() => _look.GetHashCode();

    private static bool Same(Brush first, Brush second) =>
        first is SolidColorBrush one && second is SolidColorBrush other
            ? one.Color == other.Color && one.Opacity == other.Opacity
            : Equals(first, second);

    private static SolidColorBrush BrushOf(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();

        return brush;
    }

    private sealed record Look
    {
        public Brush ForegroundBrush { get; init; }

        public Brush BackgroundBrush { get; init; }

        public Typeface Typeface { get; init; }

        public double? FontRenderingEmSize { get; init; }

        public double? FontHintingEmSize { get; init; }

        public TextDecorationCollection TextDecorations { get; init; }

        public TextEffectCollection TextEffects { get; init; }

        public CultureInfo CultureInfo { get; init; }

        public bool? Bold { get; init; }

        public bool? Italic { get; init; }

        public double? ForegroundOpacity { get; init; }

        public double? BackgroundOpacity { get; init; }
    }
}

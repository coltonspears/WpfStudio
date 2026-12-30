using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Tells whether a font has ligatures. WPF does not say, and a font's own tables name features it uses for other things as well, so a
/// sample is laid out with and without them and the glyphs are compared.
/// </summary>
internal static class LigatureDetector
{
    private const string Sample = "=> != == === >= <= -> --> && || :: ?? ?. // /* */ fi fl";

    /// <summary>
    /// Whether the first installed font of <paramref name="font"/> draws some characters as one.
    /// </summary>
    public static bool HasLigatures(FontFamily font)
    {
        var joined = GlyphsOf(font, new DefaultTextRunTypographyProperties());
        var plain = GlyphsOf(font, new PlainTypography());

        return !joined.SequenceEqual(plain);
    }

    private static List<ushort> GlyphsOf(FontFamily font, TextRunTypographyProperties typography)
    {
        var typeface = new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var properties = new RunProperties(typeface, typography);

        using var formatter = TextFormatter.Create();
        using var line = formatter.FormatLine(new SampleSource(properties), 0, 0, new ParagraphProperties(properties), null);

        return
        [
            .. line
                .GetIndexedGlyphRuns()
                .SelectMany(run => run.GlyphRun.GlyphIndices),
        ];
    }

    private sealed class SampleSource(TextRunProperties properties) : TextSource
    {
        public override TextRun GetTextRun(int textSourceCharacterIndex) =>
            textSourceCharacterIndex < Sample.Length
                ? new TextCharacters(Sample, textSourceCharacterIndex, Sample.Length - textSourceCharacterIndex, properties)
                : new TextEndOfParagraph(1);

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) =>
            textSourceCharacterIndex;
    }

    private sealed class RunProperties(Typeface typeface, TextRunTypographyProperties typography) : TextRunProperties
    {
        private const double Size = 13;

        public override Typeface Typeface => typeface;

        public override TextRunTypographyProperties TypographyProperties => typography;

        public override double FontRenderingEmSize => Size;

        public override double FontHintingEmSize => Size;

        public override Brush ForegroundBrush => Brushes.Black;

        public override Brush? BackgroundBrush => null;

        public override CultureInfo CultureInfo => CultureInfo.InvariantCulture;

        public override TextDecorationCollection? TextDecorations => null;

        public override TextEffectCollection? TextEffects => null;
    }

    private sealed class ParagraphProperties(TextRunProperties properties) : TextParagraphProperties
    {
        public override TextRunProperties DefaultTextRunProperties => properties;

        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

        public override TextAlignment TextAlignment => TextAlignment.Left;

        public override TextWrapping TextWrapping => TextWrapping.NoWrap;

        public override TextMarkerProperties? TextMarkerProperties => null;

        public override bool FirstLineInParagraph => true;

        public override double LineHeight => 0;

        public override double Indent => 0;
    }
}

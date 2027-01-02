using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Formatting;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// Translates between the two forms in which the look of a text is given.
/// </summary>
internal static class FormatReader
{
    /// <summary>
    /// Reads a look.
    /// </summary>
    /// <param name="properties">The look as a list of named values.</param>
    public static TextFormattingRunProperties Read(ResourceDictionary properties)
    {
        var look = TextFormattingRunProperties.CreateTextFormattingRunProperties();
        look = Get<Brush>(properties, EditorFormatDefinition.ForegroundBrushId) is { } foreground ? look.SetForegroundBrush(foreground) : look;
        look = Get<Brush>(properties, EditorFormatDefinition.BackgroundBrushId) is { } background ? look.SetBackgroundBrush(background) : look;
        look = Get<Typeface>(properties, ClassificationFormatDefinition.TypefaceId) is { } typeface ? look.SetTypeface(typeface) : look;
        look = Get<TextDecorationCollection>(properties, ClassificationFormatDefinition.TextDecorationsId) is { } lines ? look.SetTextDecorations(lines) : look;
        look = Get<TextEffectCollection>(properties, ClassificationFormatDefinition.TextEffectsId) is { } effects ? look.SetTextEffects(effects) : look;
        look = Get<CultureInfo>(properties, ClassificationFormatDefinition.CultureInfoId) is { } culture ? look.SetCultureInfo(culture) : look;
        look = properties[ClassificationFormatDefinition.IsBoldId] is bool isBold ? look.SetBold(isBold) : look;
        look = properties[ClassificationFormatDefinition.IsItalicId] is bool isItalic ? look.SetItalic(isItalic) : look;
        look = properties[ClassificationFormatDefinition.FontRenderingSizeId] is double size ? look.SetFontRenderingEmSize(size) : look;
        look = properties[ClassificationFormatDefinition.FontHintingSizeId] is double hinting ? look.SetFontHintingEmSize(hinting) : look;
        look = properties[ClassificationFormatDefinition.ForegroundOpacityId] is double opacity ? look.SetForegroundOpacity(opacity) : look;

        return properties[ClassificationFormatDefinition.BackgroundOpacityId] is double backgroundOpacity ? look.SetBackgroundOpacity(backgroundOpacity) : look;
    }

    private static T? Get<T>(ResourceDictionary properties, string name)
        where T : class => properties[name] as T;
}

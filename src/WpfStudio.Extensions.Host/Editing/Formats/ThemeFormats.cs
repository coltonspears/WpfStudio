using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Editing.Defaults;

namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// The looks that extensions expect to find although no extension defines them.
/// </summary>
internal static class ThemeFormats
{
    private static readonly Dictionary<string, ThemeFormat> s_formats = new ThemeFormat[]
    {
        new("Plain Text", "Text", "Editor"),
        new("text", "Text"),
        new("TextView Background", null, "Editor"),
        new("Selected Text", null, "EditorSelection"),
        new("Inactive Selected Text", null, "InactiveSelection"),
        new("Caret", "Caret"),
        new("Line Number", "GutterText", "Editor"),
        new("Indicator Margin", null, "Editor"),
        new("Visible Whitespace", "Subtle"),
        new("CurrentLineActiveFormat", "EditorLine", "EditorLine"),
        new("CurrentLineInactiveFormat", "EditorLine", "EditorLine"),
        new("outlining.square", "Muted", "Editor"),
        new("outlining.verticalrule", "Border"),
        new("outlining.collapsehintadornment", "Border", "Selection"),
        new("brace matching", "Accent", "Selection"),
        new("MarkerFormatDefinition/HighlightedReference", "Border", "InactiveSelection"),
        new("MarkerFormatDefinition/HighlightedDefinition", "Border", "InactiveSelection"),
        new("MarkerFormatDefinition/HighlightedWrittenReference", "Border", "InactiveSelection"),
        new("MarkerFormatDefinition/FindHighlight", "Border", "WarningSoft"),
        new(PredefinedErrorTypeNames.SyntaxError, "Danger"),
        new(PredefinedErrorTypeNames.CompilerError, "Danger"),
        new(PredefinedErrorTypeNames.OtherError, "Danger"),
        new(PredefinedErrorTypeNames.Warning, "Warning"),
        new(PredefinedErrorTypeNames.Suggestion, "Muted"),
        new(PredefinedErrorTypeNames.HintedSuggestion, "Muted"),
    }.Concat(StandardClassifications.Formats).ToDictionary(format => format.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes the look for a name.
    /// </summary>
    /// <param name="name">Visual Studio's name.</param>
    /// <param name="theme">The theme.</param>
    /// <returns>The look, without anything in it when the name isn't known.</returns>
    public static ResourceDictionary Create(string name, IIdeTheme theme)
    {
        var properties = new ResourceDictionary();
        if (!s_formats.TryGetValue(name, out var format))
        {
            return properties;
        }

        if (format.Foreground is not null)
        {
            var color = ColorOf(theme.ColorOf(format.Foreground));
            properties[EditorFormatDefinition.ForegroundColorId] = color;
            properties[EditorFormatDefinition.ForegroundBrushId] = BrushOf(color);
        }

        if (format.Background is not null)
        {
            var color = ColorOf(theme.ColorOf(format.Background));
            properties[EditorFormatDefinition.BackgroundColorId] = color;
            properties[EditorFormatDefinition.BackgroundBrushId] = BrushOf(color);
            properties[MarkerFormatDefinition.FillId] = BrushOf(color);
        }

        return properties;
    }

    private static Color ColorOf(uint color) => Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

    private static SolidColorBrush BrushOf(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();

        return brush;
    }
}

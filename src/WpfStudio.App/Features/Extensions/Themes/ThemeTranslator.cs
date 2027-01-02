using System.Windows.Media;
using WpfStudio.App.Services;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// Makes a palette of WpfStudio from a theme of Visual Studio.
/// </summary>
internal static class ThemeTranslator
{
    // What the Web Content Accessibility Guidelines ask of ordinary text.
    private const double Readable = 4.5;

    // Visual Studio's own light theme, under the id that light themes name as the one they build on.
    private static readonly Guid _light = new("de3dbbcd-f642-433c-8353-8f1df4370aba");

    private static readonly IReadOnlyList<string> _behindText = ["WindowBrush", "HoverBrush", "PressedBrush", "SelectionBrush", "InactiveSelectionBrush", "RaisedBrush"];

    /// <summary>
    /// Translates a theme. Colors that it lacks are mixed from those it has, or come from the built-in theme nearest to it.
    /// </summary>
    /// <param name="theme">The theme.</param>
    public static Palette Translate(ExtensionTheme theme)
    {
        var found = Find(theme);
        var editor = EditorOf(theme, found);
        var nearest = editor.ContrastWith(Colors.Black) > editor.ContrastWith(Colors.White) ? Palette.Light : Palette.Dark;
        var colors = Flatten(found, editor);
        AddGround(colors, editor, nearest);
        AddText(colors, theme, nearest);
        colors.TryAdd("AccentBrush", nearest.Accent);
        colors.TryAdd("SyntaxType", nearest.Colors["SyntaxType"]);
        foreach (var key in _behindText.Where(key => colors.TryGetValue(key, out var behind) && behind.ContrastWith(colors["TextBrush"]) < Readable))
        {
            // Visual Studio has a color of its own for text on these, and WpfStudio only the one.
            colors.Remove(key);
        }

        foreach (var mixed in MixedColor.All.Where(mixed => !colors.ContainsKey(mixed.Key)))
        {
            colors[mixed.Key] = colors[mixed.From].Toward(colors[mixed.To], mixed.Share);
        }

        colors["OnAccentBrush"] = Opposite(colors["AccentFillBrush"]);
        colors["FoldRegionBrush"] = colors["AccentBrush"] with { A = nearest.Colors["FoldRegionBrush"].A };

        return nearest.With(theme.Name, colors);
    }

    private static Dictionary<string, Color> Find(ExtensionTheme theme)
    {
        var found = new Dictionary<string, Color>();
        foreach (var source in ThemeSources.All)
        {
            if (!found.ContainsKey(source.Key) && source.ValueIn(theme) is { } value)
            {
                found[source.Key] = Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
            }
        }

        return found;
    }

    private static Color EditorOf(ExtensionTheme theme, Dictionary<string, Color> found)
    {
        if (found.TryGetValue("EditorBrush", out var editor))
        {
            return editor;
        }

        return theme.Base == _light ? Palette.Light.Editor : found.GetValueOrDefault("SurfaceBrush", Palette.Dark.Editor);
    }

    private static Dictionary<string, Color> Flatten(Dictionary<string, Color> found, Color editor) => found.ToDictionary(
        color => color.Key,
        color => color.Value.Over(color.Key == "EditorBrush" ? Colors.Black : editor));

    private static void AddGround(Dictionary<string, Color> colors, Color editor, Palette nearest)
    {
        colors.TryAdd("EditorBrush", editor);

        // Panes and editors share the color of text here, so a theme with light panes around a dark editor gets dark panes.
        if (colors.TryGetValue("SurfaceBrush", out var surface) && surface.ContrastWith(nearest.Text) < Readable)
        {
            colors.Remove("SurfaceBrush");
            colors.Remove("WindowBrush");
        }

        colors.TryAdd("SurfaceBrush", editor);
    }

    private static void AddText(Dictionary<string, Color> colors, ExtensionTheme theme, Palette nearest)
    {
        var plain = new ColorSource("TextBrush", "Text Editor", "Plain Text", ColorPart.Foreground).ValueIn(theme) is { } value
            ? Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : nearest.Text;
        if (!colors.TryGetValue("TextBrush", out var text) || !IsReadable(text, colors))
        {
            colors["TextBrush"] = IsReadable(plain, colors) ? plain : nearest.Text;
        }

        foreach (var key in new[] { "MutedBrush", "SubtleBrush" })
        {
            if (colors.TryGetValue(key, out var quiet) && quiet.ContrastWith(colors["SurfaceBrush"]) < 2)
            {
                colors.Remove(key);
            }
        }
    }

    private static bool IsReadable(Color text, Dictionary<string, Color> colors) =>
        text.ContrastWith(colors["EditorBrush"]) >= Readable
        && text.ContrastWith(colors["SurfaceBrush"]) >= Readable;

    private static Color Opposite(Color color) => color.ContrastWith(Colors.White) >= color.ContrastWith(Colors.Black) ? Colors.White : Colors.Black;
}

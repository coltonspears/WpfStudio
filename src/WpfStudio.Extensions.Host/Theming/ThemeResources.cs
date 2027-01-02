using System.Reflection;
using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Theming;

/// <summary>
/// The colours, fonts and styles that the windows of extensions look up under Visual Studio's names.
/// </summary>
/// <param name="theme">WpfStudio's theme.</param>
public sealed class ThemeResources(IIdeTheme theme)
{
    private static readonly Type[] ColorLists =
    [
        typeof(EnvironmentColors),
        typeof(CommonControlsColors),
        typeof(CommonDocumentColors),
        typeof(HeaderColors),
        typeof(InfoBarColors),
        typeof(ProgressBarColors),
        typeof(SearchControlColors),
        typeof(StartPageColors),
        typeof(ThemedDialogColors),
        typeof(TreeViewColors)
    ];

    private static readonly Lazy<IReadOnlyList<ThemeResourceKey>> ColorKeys = new(() => [.. ColorLists.SelectMany(KeysOf).OfType<ThemeResourceKey>()]);
    private static readonly Lazy<IReadOnlyList<object>> BrushTexts = new(() => KeysOf(typeof(VsBrushes)));
    private static readonly Lazy<IReadOnlyList<object>> ColorTexts = new(() => KeysOf(typeof(VsColors)));

    // Fonts and styles, which are the same in every theme. The colours are in a dictionary within.
    private readonly ResourceDictionary _resources = [];

    /// <summary>
    /// Adds the resources to the application and keeps them there.
    /// </summary>
    /// <param name="application">The application.</param>
    public void Attach(Application application)
    {
        VSColorTheme.Source = ColorOf;
        new ThemeStyles(application, _resources).Add();
        ShowColors();
        application.Resources.MergedDictionaries.Add(_resources);
    }

    /// <summary>
    /// Takes over the colours of the theme that is in use now, and tells the extensions.
    /// </summary>
    public void Refresh()
    {
        ShowColors();
        VSColorTheme.RaiseThemeChanged();
    }

    // Reading the fields behind the properties takes a tenth of the time that calling thousands of properties does.
    private static IReadOnlyList<object> KeysOf(Type list) =>
    [
        .. list
            .GetFields(BindingFlags.NonPublic | BindingFlags.Static)
            .Select(field => field.GetValue(null))
            .OfType<object>()
    ];

    private static string NameOf(object key) => key.ToString() is { } text ? text[(text.IndexOf('.', StringComparison.Ordinal) + 1)..] : "";

    // All at once: every change to resources that are in use makes the whole window look its own up again.
    private void ShowColors()
    {
        var colors = MakeColors();
        var used = _resources.MergedDictionaries;
        if (used.Count == 0)
        {
            used.Add(colors);
        }
        else
        {
            used[0] = colors;
        }
    }

    private ResourceDictionary MakeColors()
    {
        var colors = new ResourceDictionary();
        // The names are in the thousands and the colours few, so each brush serves many names.
        var brushes = new Dictionary<Color, SolidColorBrush>();
        foreach (var key in ColorKeys.Value)
        {
            var color = ColorOf(key);
            colors[key] = key.KeyType is ThemeResourceKeyType.BackgroundBrush or ThemeResourceKeyType.ForegroundBrush ? BrushOf(color, brushes) : color;
        }

        foreach (var key in BrushTexts.Value)
        {
            colors[key] = BrushOf(ColorOf(NameOf(key)), brushes);
        }

        foreach (var key in ColorTexts.Value)
        {
            colors[key] = ColorOf(NameOf(key));
        }

        return colors;
    }

    private Color ColorOf(ThemeResourceKey key) =>
        ColorOf(key.Name + (key.KeyType is ThemeResourceKeyType.ForegroundBrush or ThemeResourceKeyType.ForegroundColor ? "Text" : ""));

    private Color ColorOf(string name)
    {
        var value = theme.ColorOf(ThemeNames.Of(name));

        return Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static SolidColorBrush BrushOf(Color color, Dictionary<Color, SolidColorBrush> made)
    {
        if (made.TryGetValue(color, out var known))
        {
            return known;
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        made[color] = brush;

        return brush;
    }
}

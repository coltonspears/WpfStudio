using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// The colours of the theme.
/// </summary>
public static class VSColorTheme
{
    public static event ThemeChangedEventHandler ThemeChanged;

    internal static Func<ThemeResourceKey, System.Windows.Media.Color> Source { get; set; }

    public static System.Drawing.Color GetThemedColor(ThemeResourceKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var color = Source?.Invoke(key) ?? System.Windows.Media.Colors.Gray;
        return System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    internal static void RaiseThemeChanged()
    {
        ThemeChanged?.Invoke(new ThemeChangedEventArgs(0));
    }
}

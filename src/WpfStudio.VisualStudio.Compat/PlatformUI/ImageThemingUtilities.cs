using System.Windows;
using System.Windows.Media;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// Fits pictures to the background they show on. WpfStudio's icons already fit its theme.
/// </summary>
public static class ImageThemingUtilities
{
    public static readonly DependencyProperty ImageBackgroundColorProperty = DependencyProperty.RegisterAttached(
        "ImageBackgroundColor", typeof(Color), typeof(ImageThemingUtilities), new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty ThemeScrollBarsProperty = DependencyProperty.RegisterAttached(
        "ThemeScrollBars", typeof(bool?), typeof(ImageThemingUtilities), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static Color GetImageBackgroundColor(DependencyObject obj)
    {
        return (Color)obj.GetValue(ImageBackgroundColorProperty);
    }

    public static void SetImageBackgroundColor(DependencyObject obj, Color value)
    {
        obj.SetValue(ImageBackgroundColorProperty, value);
    }

    public static bool? GetThemeScrollBars(DependencyObject element)
    {
        return (bool?)element.GetValue(ThemeScrollBarsProperty);
    }

    public static void SetThemeScrollBars(DependencyObject element, bool? value)
    {
        element.SetValue(ThemeScrollBarsProperty, value);
    }
}

using System.Windows;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// Asks for the IDE's looks for plain controls. WpfStudio's own looks are there for every control already, so nothing is left to load.
/// </summary>
public static class ThemedDialogStyleLoader
{
    public static readonly DependencyProperty UseDefaultThemedDialogStylesProperty = DependencyProperty.RegisterAttached(
        "UseDefaultThemedDialogStyles", typeof(bool), typeof(ThemedDialogStyleLoader), new FrameworkPropertyMetadata(false));

    public static bool GetUseDefaultThemedDialogStyles(FrameworkElement element)
    {
        return (bool)element.GetValue(UseDefaultThemedDialogStylesProperty);
    }

    public static void SetUseDefaultThemedDialogStyles(FrameworkElement element, bool value)
    {
        element.SetValue(UseDefaultThemedDialogStylesProperty, value);
    }
}

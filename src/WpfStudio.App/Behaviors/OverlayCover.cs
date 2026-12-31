using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Tells the terminals under an element while an overlay lies over them. The overlays are the element's neighbours with a higher
/// <see cref="Panel.ZIndexProperty"/>, so one that is added to the window needs nothing further.
/// </summary>
public static class OverlayCover
{
    /// <summary>
    /// Whether the terminals under an element are told about the overlays beside it.
    /// </summary>
    public static readonly DependencyProperty IsWatchedProperty =
        DependencyProperty.RegisterAttached("IsWatched", typeof(bool), typeof(OverlayCover), new PropertyMetadata(false, OnIsWatchedChanged));

    /// <summary>
    /// Gets whether the terminals under an element are told about the overlays beside it.
    /// </summary>
    public static bool GetIsWatched(DependencyObject element) => (bool)element.GetValue(IsWatchedProperty);

    /// <summary>
    /// Sets whether the terminals under an element are told about the overlays beside it.
    /// </summary>
    public static void SetIsWatched(DependencyObject element, bool value) => element.SetValue(IsWatchedProperty, value);

    private static void OnIsWatchedChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is FrameworkElement covered && args.NewValue is true)
        {
            covered.Loaded += OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        var covered = (FrameworkElement)sender;
        covered.Loaded -= OnLoaded;
        if (VisualTreeHelper.GetParent(covered) is not Panel panel)
        {
            return;
        }

        UIElement[] overlays =
        [
            .. panel.Children
                .OfType<UIElement>()
                .Where(neighbour => Panel.GetZIndex(neighbour) > Panel.GetZIndex(covered))
        ];
        foreach (var overlay in overlays)
        {
            overlay.IsVisibleChanged += (_, _) => Update(covered, overlays);
        }

        Update(covered, overlays);
    }

    private static void Update(FrameworkElement covered, UIElement[] overlays) =>
        TerminalSurface.SetIsCovered(covered, overlays.Any(overlay => overlay.IsVisible));
}

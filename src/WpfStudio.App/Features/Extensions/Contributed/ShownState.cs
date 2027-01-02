using System.Windows;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Tells a view model whether its view can be seen. WPF's own property is read-only and cannot be bound back.
/// </summary>
public static class ShownState
{
    /// <summary>
    /// Whether the element can be seen. Bind it one way to the source, or both ways.
    /// </summary>
    public static readonly DependencyProperty IsShownProperty =
        DependencyProperty.RegisterAttached("IsShown", typeof(bool), typeof(ShownState), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>
    /// Whether to keep <see cref="IsShownProperty"/> up to date.
    /// </summary>
    public static readonly DependencyProperty IsWatchedProperty =
        DependencyProperty.RegisterAttached("IsWatched", typeof(bool), typeof(ShownState), new PropertyMetadata(false, OnIsWatchedChanged));

    /// <summary>
    /// Gets whether the element can be seen.
    /// </summary>
    public static bool GetIsShown(DependencyObject element) => (bool)element.GetValue(IsShownProperty);

    /// <summary>
    /// Sets whether the element can be seen.
    /// </summary>
    public static void SetIsShown(DependencyObject element, bool value) => element.SetValue(IsShownProperty, value);

    /// <summary>
    /// Gets whether the state is kept up to date.
    /// </summary>
    public static bool GetIsWatched(DependencyObject element) => (bool)element.GetValue(IsWatchedProperty);

    /// <summary>
    /// Sets whether the state is kept up to date.
    /// </summary>
    public static void SetIsWatched(DependencyObject element, bool value) => element.SetValue(IsWatchedProperty, value);

    private static void OnIsWatchedChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not FrameworkElement element)
        {
            return;
        }

        element.IsVisibleChanged -= OnIsVisibleChanged;
        element.Loaded -= OnLoaded;
        if (args.NewValue is true)
        {
            element.IsVisibleChanged += OnIsVisibleChanged;
            element.Loaded += OnLoaded;
            element.SetCurrentValue(IsShownProperty, element.IsVisible);
        }
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args) =>
        ((UIElement)sender).SetCurrentValue(IsShownProperty, args.NewValue);

    // A binding that attaches after the element became visible takes the source's old value, so say it once more.
    private static void OnLoaded(object sender, RoutedEventArgs args) =>
        ((UIElement)sender).SetCurrentValue(IsShownProperty, ((UIElement)sender).IsVisible);
}

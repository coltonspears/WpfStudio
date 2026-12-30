using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Gives the keyboard to an element when its window opens.
/// </summary>
public static class InitialFocus
{
    /// <summary>
    /// Whether the element wants the keyboard when its window opens.
    /// </summary>
    public static readonly DependencyProperty IsWantedProperty =
        DependencyProperty.RegisterAttached("IsWanted", typeof(bool), typeof(InitialFocus), new PropertyMetadata(false, OnIsWantedChanged));

    /// <summary>
    /// Gets whether the element wants the keyboard when its window opens.
    /// </summary>
    public static bool GetIsWanted(DependencyObject element) => (bool)element.GetValue(IsWantedProperty);

    /// <summary>
    /// Sets whether the element wants the keyboard when its window opens.
    /// </summary>
    public static void SetIsWanted(DependencyObject element, bool value) => element.SetValue(IsWantedProperty, value);

    private static void OnIsWantedChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnLoaded;
        if (args.NewValue is not true)
        {
            return;
        }

        // A binding can give its value after the element was loaded.
        if (element.IsLoaded)
        {
            Focus(element);
        }
        else
        {
            element.Loaded += OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        var element = (FrameworkElement)sender;
        element.Loaded -= OnLoaded;
        Focus(element);
    }

    // After layout: the window may be opening just now, and nothing in it can be focused before it is shown.
    private static void Focus(FrameworkElement element) => _ = element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        element.Focus();
        if (element is TextBox box)
        {
            box.SelectAll();
        }
    });
}

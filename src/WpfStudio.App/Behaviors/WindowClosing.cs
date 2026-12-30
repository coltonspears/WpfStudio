using System.Windows;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Closes a window when its view model is done.
/// </summary>
public static class WindowClosing
{
    /// <summary>
    /// Whether the window's work is done, which closes it.
    /// </summary>
    public static readonly DependencyProperty IsDoneProperty =
        DependencyProperty.RegisterAttached("IsDone", typeof(bool), typeof(WindowClosing), new PropertyMetadata(false, OnIsDoneChanged));

    /// <summary>
    /// Gets whether the window's work is done.
    /// </summary>
    public static bool GetIsDone(DependencyObject window) => (bool)window.GetValue(IsDoneProperty);

    /// <summary>
    /// Sets whether the window's work is done.
    /// </summary>
    public static void SetIsDone(DependencyObject window, bool value) => window.SetValue(IsDoneProperty, value);

    private static void OnIsDoneChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is Window window && args.NewValue is true)
        {
            window.Close();
        }
    }
}

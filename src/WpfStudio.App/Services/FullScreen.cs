using System.Windows;

namespace WpfStudio.App.Services;

/// <summary>
/// Shows a window over its whole screen. Windows lets a maximized window cover the taskbar when it has no caption and no
/// resize frame, and still moves it along when the screen changes, which a window sized by hand would not get.
/// </summary>
public static class FullScreen
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached("IsOn", typeof(bool), typeof(FullScreen),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, Changed));
    private static readonly DependencyProperty BeforeProperty = DependencyProperty.RegisterAttached("Before", typeof(Before), typeof(FullScreen));

    public static bool GetIsOn(DependencyObject target) => (bool)target.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject target, bool value) => target.SetValue(IsOnProperty, value);

    private sealed record Before(WindowState State, WindowStyle Style, ResizeMode ResizeMode);

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Window window) return;
        if (args.NewValue is true) Enter(window);
        else Leave(window);
    }

    private static void Enter(Window window)
    {
        window.SetValue(BeforeProperty, new Before(window.WindowState, window.WindowStyle, window.ResizeMode));
        // A window that is already maximized keeps the size it has, so it is maximized anew.
        window.WindowState = WindowState.Normal;
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.CanMinimize;
        window.WindowState = WindowState.Maximized;
        window.StateChanged += StateChanged;
    }

    private static void Leave(Window window)
    {
        window.StateChanged -= StateChanged;
        if (window.GetValue(BeforeProperty) is not Before before) return;
        window.ClearValue(BeforeProperty);
        window.WindowState = WindowState.Normal;
        window.ResizeMode = before.ResizeMode;
        window.WindowStyle = before.Style;
        window.WindowState = before.State == WindowState.Minimized ? WindowState.Normal : before.State;
    }

    /// <summary>Restored from the taskbar's menu or with Win+Down: it is an ordinary window again.</summary>
    private static void StateChanged(object? sender, EventArgs args)
    {
        if (sender is Window { WindowState: WindowState.Normal } window) window.SetCurrentValue(IsOnProperty, false);
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Services;

/// <summary>
/// Window frame integration: matches the Windows 11 border, caption and dark-mode frame to the
/// studio palette, and lets the custom maximize button participate in Snap Layouts.
/// </summary>
public static class WindowChromeService
{
    private const int DwmUseImmersiveDarkMode = 20, DwmUseImmersiveDarkModeBefore20H1 = 19, DwmCornerPreference = 33, DwmBorderColor = 34, DwmCaptionColor = 35, DwmTextColor = 36;
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Applies frame colours to a window that has a handle; later windows call <see cref="IThemeService.Track"/>.</summary>
    public static void ApplyFrame(Window window, Palette palette)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int dark = palette.IsLight ? 0 : 1;
            // Windows 10 builds before 19041 reject the documented id and know this attribute by the older one.
            if (DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref dark, sizeof(int)) != 0) _ = DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
            int round = 2; _ = DwmSetWindowAttribute(hwnd, DwmCornerPreference, ref round, sizeof(int));
            int border = ColorRef(palette.WindowFrame); _ = DwmSetWindowAttribute(hwnd, DwmBorderColor, ref border, sizeof(int));
            int caption = ColorRef(palette.Window); _ = DwmSetWindowAttribute(hwnd, DwmCaptionColor, ref caption, sizeof(int));
            int text = ColorRef(palette.Text); _ = DwmSetWindowAttribute(hwnd, DwmTextColor, ref text, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private static int ColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);
}

/// <summary>Caption buttons and maximized-bounds handling for a WindowChrome-based window.</summary>
public sealed class TitleBarController
{
    private const int WmNcHitTest = 0x0084, WmNcMouseMove = 0x00A0, WmNcLButtonDown = 0x00A1, WmNcLButtonUp = 0x00A2, WmNcMouseLeave = 0x02A2, WmMouseMove = 0x0200;
    private const int WmWindowPosChanged = 0x0047, WmDpiChanged = 0x02E0;
    private const int HtMaxButton = 9, MonitorDefaultToNearest = 2;
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public int Flags; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    private readonly Window _window;
    private readonly ButtonBase _maximize;
    private readonly FrameworkElement _root;

    public TitleBarController(Window window, ButtonBase maximize, FrameworkElement root)
    {
        _window = window; _maximize = maximize; _root = root;
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => ToggleMaximize()));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => ToggleMaximize()));
        window.StateChanged += (_, _) => UpdateBounds();
        // Added after WindowChrome's own hook, so this hook sees hit tests first.
        window.SourceInitialized += (_, _) => (PresentationSource.FromVisual(window) as HwndSource)?.AddHook(Hook);
        UpdateBounds();
    }

    private void ToggleMaximize()
    {
        if (FullScreen.GetIsOn(_window)) _window.SetCurrentValue(FullScreen.IsOnProperty, false);
        else if (_window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(_window);
        else SystemCommands.MaximizeWindow(_window);
    }

    private void UpdateBounds()
    {
        var margin = _window.WindowState == WindowState.Maximized ? MaximizedInset() : new Thickness(0);
        if (_root.Margin != margin) _root.Margin = margin;
    }

    /// <summary>
    /// A maximized WindowChrome window is sized past the monitor by its invisible resize frame, and that
    /// overhang depends on the monitor's DPI (and on Windows' rounding), not on the primary monitor's
    /// metrics. Measure the real overhang against the monitor's work area so content ends exactly at the
    /// taskbar on every display.
    /// </summary>
    private Thickness MaximizedInset()
    {
        var hwnd = new WindowInteropHelper(_window).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var window) || !GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info))
        {
            var frame = SystemParameters.WindowNonClientFrameThickness;
            return new Thickness(frame.Left, frame.Left, frame.Right, frame.Bottom);
        }
        var dpi = VisualTreeHelper.GetDpi(_window);
        // In full screen the window has no frame past the screen, and the taskbar is behind it.
        var work = FullScreen.GetIsOn(_window) ? info.Monitor : info.Work;
        return new Thickness(
            Math.Max(0, work.Left - window.Left) / dpi.DpiScaleX,
            Math.Max(0, work.Top - window.Top) / dpi.DpiScaleY,
            Math.Max(0, window.Right - work.Right) / dpi.DpiScaleX,
            Math.Max(0, window.Bottom - work.Bottom) / dpi.DpiScaleY);
    }

    /// <summary>The screen, without its taskbar, that most of a visual's window is on, in pixels. Null for one in no window.</summary>
    internal static System.Windows.Rect? WorkArea(Visual visual)
    {
        var info = new MonitorInfo
        {
            Size = Marshal.SizeOf<MonitorInfo>()
        };
        if (PresentationSource.FromVisual(visual) is not HwndSource source || !GetMonitorInfo(MonitorFromWindow(source.Handle, MonitorDefaultToNearest), ref info)) return null;
        return new(new Point(info.Work.Left, info.Work.Top), new Point(info.Work.Right, info.Work.Bottom));
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case WmWindowPosChanged:
            case WmDpiChanged:
                // Moving a maximized window to another monitor changes its overhang without a state change.
                if (_window.WindowState == WindowState.Maximized) _ = _window.Dispatcher.BeginInvoke(UpdateBounds);
                break;
            case WmNcHitTest:
                if (_maximize.IsVisible && _maximize.IsEnabled && OverMaximize(lParam))
                {
                    Ui.SetIsChromeHover(_maximize, true);
                    handled = true;
                    return new IntPtr(HtMaxButton);
                }
                Clear();
                break;
            case WmNcLButtonDown when wParam.ToInt32() == HtMaxButton:
                Ui.SetIsChromePressed(_maximize, true);
                handled = true;
                break;
            case WmNcLButtonUp when wParam.ToInt32() == HtMaxButton:
                if (Ui.GetIsChromePressed(_maximize)) ToggleMaximize();
                Clear();
                handled = true;
                break;
            case WmNcMouseMove when wParam.ToInt32() != HtMaxButton:
            case WmNcMouseLeave:
            case WmMouseMove:
                Clear();
                break;
        }
        return IntPtr.Zero;
    }

    private void Clear()
    {
        if (Ui.GetIsChromeHover(_maximize)) Ui.SetIsChromeHover(_maximize, false);
        if (Ui.GetIsChromePressed(_maximize)) Ui.SetIsChromePressed(_maximize, false);
    }

    private bool OverMaximize(IntPtr lParam)
    {
        var value = lParam.ToInt64();
        var screen = new Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
        try
        {
            var local = _maximize.PointFromScreen(screen);
            return local.X >= 0 && local.Y >= 0 && local.X < _maximize.ActualWidth && local.Y < _maximize.ActualHeight;
        }
        catch (InvalidOperationException) { return false; }
    }
}

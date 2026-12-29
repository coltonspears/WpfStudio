using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed partial class FullScreenTests
{
    [Theory]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public Task CoversTheScreenAndGoesBack(WindowState state) => WpfTest.RunAsync(() =>
    {
        var window = new Window { Width = 400, Height = 300, ShowActivated = false, ShowInTaskbar = false };
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = 40, GlassFrameThickness = new Thickness(0, 0, 0, 1) });
        window.Show();
        try
        {
            window.WindowState = state;
            WpfTest.Settle();
            var before = Bounds(window);

            FullScreen.SetIsOn(window, true);
            WpfTest.Settle();
            Assert.Equal(Screen(window), Bounds(window));

            FullScreen.SetIsOn(window, false);
            WpfTest.Settle();
            Assert.Equal(before, Bounds(window));
            Assert.Equal((state, WindowStyle.SingleBorderWindow, ResizeMode.CanResize), (window.WindowState, window.WindowStyle, window.ResizeMode));

            FullScreen.SetIsOn(window, true);
            window.WindowState = WindowState.Normal;
            WpfTest.Settle();
            Assert.False(FullScreen.GetIsOn(window));
        }
        finally
        {
            window.Close();
        }
    });

    private static Rect Bounds(Window window)
    {
        Assert.True(GetWindowRect(new WindowInteropHelper(window).Handle, out var rect));
        return rect;
    }

    private static Rect Screen(Window window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Assert.True(GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(window).Handle, 2), ref info));
        return info.Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Rect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public int Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}

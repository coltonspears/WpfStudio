using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using WpfStudio.App.Behaviors;

namespace WpfStudio.App.Tests;

/// <summary>
/// A pointer that a test moves over an open menu. The menu gets the messages of a mouse, and nothing from the real one.
/// </summary>
internal sealed class FakePointer : IMenuPointer, IDisposable
{
    private const int MouseMove = 0x0200;

    private Point _position;
    private bool _isMoving;

    public FakePointer()
    {
        InputManager.Current.PreProcessInput += OnPreProcessInput;
    }

    public Point PositionOnScreen(FrameworkElement element) => _position;

    /// <summary>
    /// Moves the pointer to a place on the screen, in pixels.
    /// </summary>
    public void MoveTo(Point screen)
    {
        nint window = GetCapture();
        if (window == 0)
        {
            throw new InvalidOperationException("No menu is open: none has captured the mouse.");
        }

        var client = new NativePoint((int)screen.X, (int)screen.Y);
        if (!ScreenToClient(window, ref client))
        {
            throw new Win32Exception();
        }

        _position = screen;
        _isMoving = true;
        try
        {
            SendMessage(window, MouseMove, 0, (client.Y << 16) | (client.X & 0xFFFF));
        }
        finally
        {
            _isMoving = false;
        }
    }

    public void Dispose() => InputManager.Current.PreProcessInput -= OnPreProcessInput;

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs args)
    {
        if (!_isMoving && args.StagingItem.Input.Device is MouseDevice)
        {
            args.Cancel();
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetCapture();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(nint window, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }
}

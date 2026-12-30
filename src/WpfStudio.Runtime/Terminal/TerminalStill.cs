using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WpfStudio.Runtime.Terminal;

/// <summary>
/// Stands in for a terminal's browser while something in the same window lies over it. The browser is a window of its own, and
/// Windows draws it over everything WPF draws, whatever the order of the elements. So it is hidden, and a picture of it is drawn in
/// its place.
/// </summary>
internal sealed class TerminalStill(TerminalSurface surface)
{
    /// <summary>
    /// How long the browser may stay over what covers it until its picture is there.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(150);

    private int _cover;
    private bool _hadFocus;
    private bool _isShown;
    private BitmapSource? _picture;

    /// <summary>
    /// Hides the browser and shows its picture. A browser that has no picture yet, or takes long over it, is hidden without one.
    /// </summary>
    public async Task CoverAsync(WebView2 browser)
    {
        int cover = ++_cover;
        _hadFocus = browser.IsKeyboardFocusWithin;

        var picture = TakePictureAsync(browser);
        await Task.WhenAny(picture, Task.Delay(Patience));
        if (cover != _cover)
        {
            return;
        }

        browser.Visibility = Visibility.Hidden;
        _isShown = true;
        surface.InvalidateVisual();

        var taken = await picture;
        if (cover == _cover)
        {
            _picture = taken;
            surface.InvalidateVisual();
        }
    }

    /// <summary>
    /// Shows the browser again. It gets the keyboard back if it had it and nothing else has taken it since.
    /// </summary>
    public void Uncover(WebView2 browser)
    {
        Clear();
        browser.Visibility = Visibility.Visible;

        if (_hadFocus && Keyboard.FocusedElement is null or Window)
        {
            browser.Focus();
        }

        _hadFocus = false;
    }

    /// <summary>
    /// Drops the picture, and leaves alone a browser that is still having its picture taken: it may be another terminal's by now.
    /// </summary>
    public void Clear()
    {
        _cover++;
        _isShown = false;
        _picture = null;
        surface.InvalidateVisual();
    }

    /// <summary>
    /// Draws the picture where the browser was, on the terminal's own colour: there may be no picture, and the terminal may have
    /// another size by now.
    /// </summary>
    public void Draw(DrawingContext context, Brush? background)
    {
        if (!_isShown)
        {
            return;
        }

        var place = new Rect(surface.RenderSize);
        context.PushClip(new RectangleGeometry(place));
        context.DrawRectangle(background, null, place);
        if (_picture is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(surface);
            context.DrawImage(_picture, new Rect(0, 0, _picture.PixelWidth / dpi.DpiScaleX, _picture.PixelHeight / dpi.DpiScaleY));
        }

        context.Pop();
    }

    private static async Task<BitmapSource?> TakePictureAsync(WebView2 browser)
    {
        if (browser.CoreWebView2 is not { } core)
        {
            return null;
        }

        try
        {
            using var file = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
            file.Position = 0;
            var picture = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            picture.Freeze();

            return picture;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}

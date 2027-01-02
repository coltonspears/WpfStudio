using System.Windows;
using System.Windows.Media;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Where something is on the screen, in the screen's own pixels.
/// </summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The upper edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
internal sealed record ScreenPlace(int Left, int Top, int Width, int Height)
{
    /// <summary>
    /// Finds the place of a control.
    /// </summary>
    /// <param name="content">The control.</param>
    /// <returns>Null for a control that isn't shown.</returns>
    public static ScreenPlace? Of(object? content)
    {
        if (content is not FrameworkElement { IsVisible: true } control || PresentationSource.FromVisual(control) is null)
        {
            return null;
        }

        var start = control.PointToScreen(new Point(0, 0));
        var scale = VisualTreeHelper.GetDpi(control);

        return new ScreenPlace((int)start.X, (int)start.Y, (int)(control.ActualWidth * scale.DpiScaleX), (int)(control.ActualHeight * scale.DpiScaleY));
    }
}

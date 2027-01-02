using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.App.Controls;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The colours and icons of the window for extensions.
/// </summary>
public sealed class IdeTheme : IIdeTheme
{
    private const double IconSize = 16;

    // Drawn larger than it shows, so that it stays sharp on a screen with a high resolution.
    private const int IconScale = 4;

    /// <inheritdoc/>
    public uint ColorOf(string name)
    {
        // The colours of syntax have no ending.
        var found = Application.Current.TryFindResource(name + "Brush") ?? Application.Current.TryFindResource(name);
        var color = found is SolidColorBrush brush ? brush.Color : Colors.Gray;

        return ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
    }

    /// <inheritdoc/>
    public object? DrawIcon(string name)
    {
        if (!Glyph.Exists(name))
        {
            return null;
        }

        var glyph = new Glyph
        {
            Kind = name,
            Width = IconSize,
            Height = IconSize,
            Foreground = Application.Current.TryFindResource("TextBrush") as Brush ?? Brushes.Gray
        };
        glyph.Measure(new Size(IconSize, IconSize));
        glyph.Arrange(new Rect(0, 0, IconSize, IconSize));
        var picture = new RenderTargetBitmap((int)IconSize * IconScale, (int)IconSize * IconScale, 96 * IconScale, 96 * IconScale, PixelFormats.Pbgra32);
        picture.Render(glyph);
        picture.Freeze();

        return picture;
    }
}

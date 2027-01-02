using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// Finds out whether an icon can be seen on what is behind it.
/// </summary>
public static class PictureTone
{
    private const int Side = 24;
    private const int BytesPerPixel = 4;
    private const byte HalfVisible = 128;
    private const double FewestThroughShare = 0.15;
    private const double Middle = 0.5;
    private const double LeastDifference = 0.1;

    /// <summary>
    /// Whether an icon with a transparent background is as dark as a dark surface, or as light as a light one.
    /// </summary>
    public static bool IsLostOn(this BitmapSource picture, Color background)
    {
        var visible = PixelsOf(picture)
            .Chunk(BytesPerPixel)
            .Where(pixel => pixel[3] >= HalfVisible)
            .Select(pixel => Brightness(pixel[2], pixel[1], pixel[0]))
            .ToList();
        var isFilled = visible.Count > Side * Side * (1 - FewestThroughShare);
        if (isFilled || visible.Count == 0)
        {
            return false;
        }

        var surface = Brightness(background.R, background.G, background.B);

        return surface < Middle
            ? visible.Average() < surface + LeastDifference
            : visible.Average() > surface - LeastDifference;
    }

    private static byte[] PixelsOf(BitmapSource picture)
    {
        var small = new TransformedBitmap(picture, new ScaleTransform((double)Side / picture.PixelWidth, (double)Side / picture.PixelHeight));
        var plain = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var stride = plain.PixelWidth * BytesPerPixel;
        var pixels = new byte[stride * plain.PixelHeight];
        plain.CopyPixels(pixels, stride, 0);

        return pixels;
    }

    private static double Brightness(byte red, byte green, byte blue) => ((0.2126 * red) + (0.7152 * green) + (0.0722 * blue)) / byte.MaxValue;
}

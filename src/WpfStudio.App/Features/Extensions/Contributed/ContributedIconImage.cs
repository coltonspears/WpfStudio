using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Makes the pictures of added commands.
/// </summary>
public static class ContributedIconImage
{
    private const int BytesPerPixel = 4;
    private static readonly ConditionalWeakTable<IReadOnlyList<byte>, BitmapSource> Sheets = [];

    /// <summary>
    /// The picture of an icon, or null when its file cannot be read.
    /// </summary>
    public static ImageSource? Of(ContributedIcon icon)
    {
        if (icon.Image.Count == 0)
        {
            return null;
        }

        try
        {
            var sheet = Sheets.GetValue(icon.Image, Load);
            if (icon.Width <= 0 || icon.Left + icon.Width > sheet.PixelWidth || icon.Height > sheet.PixelHeight)
            {
                return icon.Width <= 0 ? sheet : null;
            }

            var part = new CroppedBitmap(sheet, new Int32Rect(icon.Left, 0, icon.Width, icon.Height));
            part.Freeze();
            return part;
        }
        catch (Exception error) when (error is NotSupportedException or IOException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    private static BitmapSource Load(IReadOnlyList<byte> file)
    {
        using var stream = new MemoryStream([.. file]);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32)
        {
            return frame;
        }

        // Windows reads a bitmap of 32 bits without its transparency, so the pixels are taken over as they are.
        var has32Bits = frame.Format == PixelFormats.Bgr32;
        BitmapSource source = has32Bits ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var stride = source.PixelWidth * BytesPerPixel;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        if (!has32Bits || !HasTransparency(pixels))
        {
            ClearBackground(pixels);
        }

        var result = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    private static bool HasTransparency(byte[] pixels)
    {
        for (var index = BytesPerPixel - 1; index < pixels.Length; index += BytesPerPixel)
        {
            if (pixels[index] != 0)
            {
                return true;
            }
        }

        return false;
    }

    // Older icons mark what is transparent with one colour: magenta, or else the colour of the first pixel.
    private static void ClearBackground(byte[] pixels)
    {
        for (var index = 0; index + 3 < pixels.Length; index += BytesPerPixel)
        {
            var isMagenta = pixels[index] == 255 && pixels[index + 1] == 0 && pixels[index + 2] == 255;
            pixels[index + 3] = isMagenta ? (byte)0 : (byte)255;
        }
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// Turns the content of a picture's file into a picture that any thread may use.
/// </summary>
public static class PictureReader
{
    // A file of a few kilobytes can claim to hold far more than fits into memory.
    private const long MaxPixels = 50_000_000;

    /// <summary>
    /// The picture, or null when it can't be read or is of no use.
    /// </summary>
    public static ImageSource? Read(byte[] content, PictureLimits limits)
    {
        try
        {
            using var stream = new MemoryStream(content);
            var header = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (header.PixelWidth < limits.MinWidth || (long)header.PixelWidth * header.PixelHeight > MaxPixels)
            {
                return null;
            }

            var isTooWide = header.PixelWidth > limits.MaxWidth;
            stream.Position = 0;

            return Load(stream, isTooWide ? limits.MaxWidth : 0);
        }
        catch (Exception error) when (error is NotSupportedException or IOException or ArgumentException or InvalidOperationException or OverflowException or COMException)
        {
            return null;
        }
    }

    private static BitmapImage Load(Stream stream, int width)
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        picture.DecodePixelWidth = width;
        picture.StreamSource = stream;
        picture.EndInit();
        picture.Freeze();

        return picture;
    }
}

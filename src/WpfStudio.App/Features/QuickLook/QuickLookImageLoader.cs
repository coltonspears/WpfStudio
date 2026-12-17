using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.Core.Files.QuickLook;

namespace WpfStudio.App.Features.QuickLook;

/// <summary>One picture in a file: the only one of a PNG, or one size of an icon, one frame of a GIF, one page of a TIFF.</summary>
public sealed record QuickLookFrame(BitmapSource Image, int PixelWidth, int PixelHeight, double DpiX, double DpiY, PixelFormat Format, bool IsReduced)
{
    public int BitsPerPixel => Format.BitsPerPixel;
    /// <summary>"256 × 256 · 32-bit", as the frame list shows it.</summary>
    public string Label => QuickLookFormat.Pixels(PixelWidth, PixelHeight) + " · " + BitsPerPixel.ToString(CultureInfo.InvariantCulture) + "-bit";
    public string DpiText => Math.Abs(DpiX - DpiY) < 0.5 ? Math.Round(DpiX).ToString(CultureInfo.InvariantCulture) + " DPI" : Math.Round(DpiX).ToString(CultureInfo.InvariantCulture) + " × " + Math.Round(DpiY).ToString(CultureInfo.InvariantCulture) + " DPI";
}

/// <summary>
/// Decodes pictures for quick look and the Markdown preview, always off the UI thread and into frozen bitmaps that any
/// thread may show. The file is read into memory first, so it is never left locked. Decoded pixels are bounded by
/// <see cref="QuickLookDecodeBudget"/>: a large frame is decoded reduced, and only the frames that fit are decoded.
/// </summary>
public static class QuickLookImageLoader
{
    /// <summary>Larger files are not decoded at all; quick look shows their size and type only.</summary>
    public const long MaximumDecodedFileBytes = 100L * 1024 * 1024;
    /// <summary>The long side of a decoded picture, in pixels.</summary>
    public const int MaximumSide = 8192;

    /// <summary>Reads the whole file without locking it against writers or deleting.</summary>
    public static async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>
    /// Decodes the frames of a picture file's bytes that fit <see cref="QuickLookDecodeBudget"/>, each reduced to its pixel
    /// budget; call it on a worker thread. <paramref name="frameCount"/> is how many frames the file holds. Throws when the
    /// bytes are not a picture, or when not even the first frame can be shown.
    /// </summary>
    public static IReadOnlyList<QuickLookFrame> Decode(byte[] bytes, int maximumSide, CancellationToken cancellationToken, out int frameCount)
    {
        // The sizes are read without decoding any pixels. The stream stays open while frames are copied out of it, and
        // only the frames shown are decoded, each at its reduced size.
        using var stream = new MemoryStream(bytes, writable: false);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
        frameCount = decoder.Frames.Count;
        if (frameCount == 0) throw new InvalidDataException("The file holds no picture.");
        var sizes = decoder.Frames.Take(QuickLookDecodeBudget.MaximumFrames).Select(frame => (frame.PixelWidth, frame.PixelHeight)).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        var first = decoder.Frames[0];
        if (QuickLookDecodeBudget.Scale(first.PixelWidth, first.PixelHeight, maximumSide) is not { } firstScale)
            throw new InvalidDataException($"At {QuickLookFormat.Pixels(first.PixelWidth, first.PixelHeight)} pixels it is too large to show, even reduced.");
        if (frameCount == 1 && firstScale < 1)
        {
            // One reduced frame: the decoder itself scales while decoding, which JPEG in particular does cheaply.
            var reduced = new BitmapImage();
            reduced.BeginInit();
            reduced.CacheOption = BitmapCacheOption.OnLoad;
            reduced.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            reduced.StreamSource = new MemoryStream(bytes, writable: false);
            reduced.DecodePixelWidth = QuickLookDecodeBudget.Reduced(first.PixelWidth, first.PixelHeight, firstScale).Width;
            reduced.EndInit();
            reduced.Freeze();
            return [new(reduced, first.PixelWidth, first.PixelHeight, first.DpiX, first.DpiY, first.Format, IsReduced: true)];
        }
        var count = QuickLookDecodeBudget.FramesToDecode(sizes, maximumSide);
        var frames = new List<QuickLookFrame>(count);
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = decoder.Frames[index];
            if (QuickLookDecodeBudget.Scale(frame.PixelWidth, frame.PixelHeight, maximumSide) is not { } scale) continue;
            BitmapSource source = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
            // Copies the pixels now, so nothing refers to the stream once it is closed.
            var image = new CachedBitmap(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            frames.Add(new(image, frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY, frame.Format, scale < 1));
        }
        return frames;
    }

    /// <summary>Reads and decodes a picture on a worker thread; the first frame, or the largest size of an icon.</summary>
    public static Task<BitmapSource?> LoadPictureAsync(string path, int maximumSide, CancellationToken cancellationToken) => Task.Run<BitmapSource?>(async () =>
    {
        if (new FileInfo(path) is not { Exists: true } file || file.Length > MaximumDecodedFileBytes) return null;
        var bytes = await ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var frames = Decode(bytes, maximumSide, cancellationToken, out _);
        return frames.OrderByDescending(frame => (long)frame.PixelWidth * frame.PixelHeight).First().Image;
    }, cancellationToken);
}

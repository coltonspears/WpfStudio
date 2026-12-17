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
/// thread may show. The file is read into memory first and decoded with <see cref="BitmapCacheOption.OnLoad"/>, so it is
/// never left locked. A picture wider or taller than the limit is decoded reduced, which keeps memory bounded.
/// </summary>
public static class QuickLookImageLoader
{
    /// <summary>Larger files are not decoded at all; quick look shows their size and type only.</summary>
    public const long MaximumDecodedFileBytes = 100L * 1024 * 1024;
    /// <summary>The long side of a decoded picture, in pixels.</summary>
    public const int MaximumSide = 8192;
    /// <summary>A TIFF can hold thousands of pages; the frame list stops here.</summary>
    public const int MaximumFrames = 256;

    /// <summary>Reads the whole file without locking it against writers or deleting.</summary>
    public static async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>Decodes every frame of a picture file's bytes; call it on a worker thread. Throws when the bytes are not a picture.</summary>
    public static IReadOnlyList<QuickLookFrame> Decode(byte[] bytes, int maximumSide, CancellationToken cancellationToken)
    {
        // A first look reads the sizes without decoding any pixels, to choose how to decode.
        using var probeStream = new MemoryStream(bytes, writable: false);
        var probe = BitmapDecoder.Create(probeStream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
        if (probe.Frames.Count == 0) throw new InvalidDataException("The file holds no picture.");
        cancellationToken.ThrowIfCancellationRequested();
        var first = probe.Frames[0];
        if (probe.Frames.Count == 1 && QuickLookZoom.ReducedDecodeWidth(first.PixelWidth, first.PixelHeight, maximumSide) is { } width)
        {
            var reduced = new BitmapImage();
            reduced.BeginInit();
            reduced.CacheOption = BitmapCacheOption.OnLoad;
            reduced.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            reduced.StreamSource = new MemoryStream(bytes, writable: false);
            reduced.DecodePixelWidth = width;
            reduced.EndInit();
            reduced.Freeze();
            return [new(reduced, first.PixelWidth, first.PixelHeight, first.DpiX, first.DpiY, first.Format, IsReduced: true)];
        }
        var decoder = BitmapDecoder.Create(new MemoryStream(bytes, writable: false), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frames = new List<QuickLookFrame>(Math.Min(decoder.Frames.Count, MaximumFrames));
        foreach (var frame in decoder.Frames.Take(MaximumFrames))
        {
            cancellationToken.ThrowIfCancellationRequested();
            BitmapSource image = frame;
            var isReduced = false;
            if (Math.Max(frame.PixelWidth, frame.PixelHeight) > maximumSide)
            {
                var scale = (double)maximumSide / Math.Max(frame.PixelWidth, frame.PixelHeight);
                image = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
                isReduced = true;
            }
            image.Freeze();
            frames.Add(new(image, frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY, frame.Format, isReduced));
        }
        return frames;
    }

    /// <summary>Reads and decodes a picture on a worker thread; the first frame, or the largest size of an icon.</summary>
    public static Task<BitmapSource?> LoadPictureAsync(string path, int maximumSide, CancellationToken cancellationToken) => Task.Run<BitmapSource?>(async () =>
    {
        if (new FileInfo(path) is not { Exists: true } file || file.Length > MaximumDecodedFileBytes) return null;
        var bytes = await ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var frames = Decode(bytes, maximumSide, cancellationToken);
        return frames.OrderByDescending(frame => (long)frame.PixelWidth * frame.PixelHeight).First().Image;
    }, cancellationToken);
}

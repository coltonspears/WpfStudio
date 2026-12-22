using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfStudio.App.Features.Documents;

/// <summary>One picture in an image file: an icon's size or a scan's page.</summary>
public sealed record ImageFrame(int Index, int Width, int Height, int BitsPerPixel, string Label);

/// <summary>
/// An image file in memory. Its header is read first, so the size of a picture is known before any memory is spent on
/// its pixels, and each picture is decoded only when it is shown. Every member may be used from any thread.
/// </summary>
public sealed class ImageFile
{
    public const long MaximumBytes = 256L * 1024 * 1024;
    /// <summary>About half a gigabyte decoded. A file of a few kilobytes can claim far more than that.</summary>
    public const long MaximumPixels = 128_000_000;
    /// <summary>A picture's orientation, as cameras store it: JPEG keeps it in its EXIF segment, TIFF in its own directory.</summary>
    private static readonly string[] OrientationQueries = ["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"];

    private readonly byte[] _bytes;

    private ImageFile(byte[] bytes, string extension)
    {
        _bytes = bytes;
        var decoder = Open();
        Format = decoder switch
        {
            PngBitmapDecoder => "PNG", JpegBitmapDecoder => "JPEG", GifBitmapDecoder => "GIF", BmpBitmapDecoder => "BMP", TiffBitmapDecoder => "TIFF", IconBitmapDecoder => "Icon",
            _ => extension.TrimStart('.').ToUpperInvariant()
        };
        var count = decoder.Frames.Count;
        if (count == 0) throw new InvalidDataException("The file contains no picture.");
        if (decoder is GifBitmapDecoder)
        {
            // A later frame of an animation holds only what changed since the one before it, so none of them is a picture by itself.
            Frames = [Describe(decoder.Frames[0], 0, "")];
            if (count > 1) Note = $"animated, showing the first of {count} frames";
        }
        else if (decoder is IconBitmapDecoder)
            Frames = [.. Enumerable.Range(0, count).Select(index => Describe(decoder.Frames[index], index, "")).Select(frame => frame with { Label = $"{frame.Width} × {frame.Height}, {frame.BitsPerPixel}-bit" })
                .OrderByDescending(frame => (long)frame.Width * frame.Height).ThenByDescending(frame => frame.BitsPerPixel)];
        else Frames = [.. Enumerable.Range(0, count).Select(index => Describe(decoder.Frames[index], index, $"Page {index + 1} of {count}"))];
    }

    /// <summary>What the content is, whatever the file is called.</summary>
    public string Format { get; }
    /// <summary>The pictures to choose from, the one to show first at the front.</summary>
    public IReadOnlyList<ImageFrame> Frames { get; }
    /// <summary>What is not shown of the file, or empty.</summary>
    public string Note { get; } = "";
    public long Length => _bytes.Length;

    /// <summary>Reads a file another program may still have open.</summary>
    /// <exception cref="InvalidDataException">The file is no image this computer can decode, or is too large to show.</exception>
    public static ImageFile Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaximumBytes) throw new InvalidDataException($"The file is larger than {MaximumBytes / 1024 / 1024} MB, which is too large to show here.");
        if (stream.Length == 0) throw new InvalidDataException("The file is empty.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return Decoding(() => new ImageFile(bytes, Path.GetExtension(path)));
    }

    /// <summary>One picture's pixels, upright and frozen.</summary>
    /// <exception cref="InvalidDataException">The picture is damaged or too large to show.</exception>
    public BitmapSource Decode(ImageFrame frame)
    {
        if ((long)frame.Width * frame.Height > MaximumPixels) throw new InvalidDataException($"The picture is {frame.Width:N0} × {frame.Height:N0} pixels, which is too large to show here.");
        return Decoding(() =>
        {
            BitmapSource source = Open().Frames[frame.Index];
            if (Upright(Orientation((BitmapFrame)source)) is { } turn) source = new TransformedBitmap(source, new MatrixTransform(turn));
            var pixels = new CachedBitmap(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            pixels.Freeze();
            return pixels;
        });
    }

    private BitmapDecoder Open() => BitmapDecoder.Create(new MemoryStream(_bytes, writable: false), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);

    private static ImageFrame Describe(BitmapFrame frame, int index, string label) => new(index, frame.PixelWidth, frame.PixelHeight, frame.Format.BitsPerPixel, label);

    /// <summary>The codecs report damaged or unknown content through whichever exception the failing step maps to.</summary>
    private static T Decoding<T>(Func<T> work)
    {
        try
        {
            return work();
        }
        catch (NotSupportedException exception)
        {
            throw new InvalidDataException("The file is not an image Windows can decode on this computer.", exception);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidOperationException or OverflowException or COMException or IOException)
        {
            throw new InvalidDataException("Windows cannot decode this image. It may be damaged, or of a variant Windows does not support.", exception);
        }
    }

    private static int Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata metadata)
                foreach (var query in OrientationQueries)
                    if (metadata.ContainsQuery(query) && metadata.GetQuery(query) is ushort orientation) return orientation;
        }
        // Formats without metadata, and metadata that is damaged, say nothing about the orientation.
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException or IOException or COMException) { }
        return 1;
    }

    /// <summary>What turns a stored picture upright, or null when it already is. The values are EXIF's: rows and columns may be swapped, mirrored or both.</summary>
    private static Matrix? Upright(int orientation) => orientation switch
    {
        2 => new Matrix(-1, 0, 0, 1, 0, 0),
        3 => new Matrix(-1, 0, 0, -1, 0, 0),
        4 => new Matrix(1, 0, 0, -1, 0, 0),
        5 => new Matrix(0, 1, 1, 0, 0, 0),
        6 => new Matrix(0, 1, -1, 0, 0, 0),
        7 => new Matrix(0, -1, -1, 0, 0, 0),
        8 => new Matrix(0, -1, 1, 0, 0, 0),
        _ => null
    };
}

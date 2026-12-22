namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>
/// A picture as rows of 32-bit pixels in blue, green, red, alpha order, top row first, with no padding between rows.
/// The same layout WPF calls Bgra32, so a view can hand its pixels over without converting them.
/// </summary>
public sealed class SnapshotImage
{
    public SnapshotImage(int width, int height, byte[] pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(pixels);
        if ((long)width * height * 4 != pixels.LongLength)
            throw new ArgumentException($"A {width} × {height} picture needs {(long)width * height * 4} bytes of pixels, not {pixels.LongLength}.", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Width × height × 4 bytes: blue, green, red, alpha.</summary>
    public byte[] Pixels { get; }
    public int Stride => Width * 4;

    /// <summary>A picture of one colour, for tests and placeholders.</summary>
    public static SnapshotImage Filled(int width, int height, byte blue, byte green, byte red, byte alpha = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = blue;
            pixels[i + 1] = green;
            pixels[i + 2] = red;
            pixels[i + 3] = alpha;
        }
        return new(width, height, pixels);
    }
}

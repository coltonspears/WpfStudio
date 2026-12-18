namespace WpfStudio.Core.Files.QuickLook;

/// <summary>
/// How much of a picture file quick look decodes. A small file can hold huge or many frames (a compressed multi-page TIFF),
/// so the limits are on decoded pixels, not on bytes: each frame is reduced to fit a pixel budget, and frames are decoded
/// from the first while they fit a budget for the whole file.
/// </summary>
public static class QuickLookDecodeBudget
{
    /// <summary>A TIFF can hold thousands of pages; no more frames than this are ever decoded.</summary>
    public const int MaximumFrames = 256;
    /// <summary>The most pixels one decoded frame holds: 8,192 × 8,192, 256 MB at 32 bits per pixel.</summary>
    public const long FramePixels = 8192L * 8192;
    /// <summary>The most pixels all decoded frames of a file hold together.</summary>
    public const long TotalPixels = 2 * FramePixels;

    /// <summary>
    /// The scale, at most 1, to decode a frame at so its long side is at most <paramref name="maximumSide"/> and it holds at
    /// most <see cref="FramePixels"/>; null when it cannot be shown, because it has no pixels or its short side would
    /// shrink below one pixel.
    /// </summary>
    public static double? Scale(int width, int height, int maximumSide = 8192)
    {
        if (width <= 0 || height <= 0 || maximumSide <= 0) return null;
        var scale = Math.Min(1, (double)maximumSide / Math.Max(width, height));
        scale = Math.Min(scale, Math.Sqrt(FramePixels / ((double)width * height)));
        return Math.Min(width, height) * scale < 1 ? null : scale;
    }

    /// <summary>The frame's size once decoded at <paramref name="scale"/>.</summary>
    public static (int Width, int Height) Reduced(int width, int height, double scale) =>
        (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));

    /// <summary>
    /// How many frames to decode, from the first: at most <see cref="MaximumFrames"/>, and only while their decoded pixels
    /// together stay within <see cref="TotalPixels"/>. A frame that cannot be shown costs nothing and is skipped.
    /// </summary>
    public static int FramesToDecode(IReadOnlyList<(int Width, int Height)> sizes, int maximumSide = 8192)
    {
        long total = 0;
        var count = 0;
        foreach (var (width, height) in sizes.Take(MaximumFrames))
        {
            if (Scale(width, height, maximumSide) is { } scale)
            {
                var (reducedWidth, reducedHeight) = Reduced(width, height, scale);
                total += (long)reducedWidth * reducedHeight;
                if (total > TotalPixels) break;
            }
            count++;
        }
        return count;
    }
}

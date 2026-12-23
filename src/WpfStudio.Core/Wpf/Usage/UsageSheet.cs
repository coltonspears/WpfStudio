using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>The pictures of a video's steps on one sheet, small and in reading order, to look the whole video over at once.</summary>
public static class UsageSheet
{
    /// <summary>More steps than this are left out: the sheet is for looking at, and must stay readable.</summary>
    public const int MaximumPictures = 24;
    private const int Gap = 8;

    /// <summary>A PNG of the pictures, two in a row or three when there are more than eight; null without one.</summary>
    public static byte[]? Make(IReadOnlyList<byte[]> pictures)
    {
        if (pictures.Count == 0) return null;
        int columns = pictures.Count == 1 ? 1 : pictures.Count > 8 ? 3 : 2;
        int divisor = columns == 1 ? 1 : columns;
        var small = pictures.Take(MaximumPictures).Select(png => Shrink(SnapshotPng.Decode(png), divisor)).ToArray();
        int cellWidth = small.Max(image => image.Width), cellHeight = small.Max(image => image.Height);
        int rows = (small.Length + columns - 1) / columns;
        int width = columns * cellWidth + (columns - 1) * Gap, height = rows * cellHeight + (rows - 1) * Gap;
        byte[] sheet = new byte[width * height * 4];
        Array.Fill(sheet, (byte)0xFF);
        for (int index = 0; index < small.Length; index++)
        {
            var image = small[index];
            int left = index % columns * (cellWidth + Gap), top = index / columns * (cellHeight + Gap);
            for (int y = 0; y < image.Height; y++)
                image.Pixels.AsSpan(y * image.Width * 4, image.Width * 4).CopyTo(sheet.AsSpan(((top + y) * width + left) * 4));
        }
        return SnapshotPng.Encode(new(width, height, sheet));
    }

    /// <summary>Every pixel is the mean of the square it stands for.</summary>
    private static SnapshotImage Shrink(SnapshotImage image, int by)
    {
        if (by == 1) return image;
        int width = Math.Max(1, image.Width / by), height = Math.Max(1, image.Height / by);
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                for (int channel = 0; channel < 4; channel++)
                {
                    int sum = 0, count = 0;
                    for (int row = y * by; row < Math.Min(image.Height, (y + 1) * by); row++)
                        for (int column = x * by; column < Math.Min(image.Width, (x + 1) * by); column++, count++)
                            sum += image.Pixels[(row * image.Width + column) * 4 + channel];
                    pixels[(y * width + x) * 4 + channel] = (byte)(sum / count);
                }
        return new(width, height, pixels);
    }
}

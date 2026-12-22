using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>
/// The three pictures the viewer shows for one result: the approved snapshot, the current render with the changed
/// regions outlined, and the differences (the current render faded, changed pixels in red, regions outlined). Made on
/// a pool thread and frozen, so the UI thread only displays them.
/// </summary>
public sealed record ViewSnapshotPictures(BitmapSource? Approved, BitmapSource? Current, BitmapSource? Differences, SnapshotComparison? Comparison, string? Problem)
{
    public static readonly ViewSnapshotPictures None = new(null, null, null, null, null);

    // Outline and highlight colours as Bgra32 pixels written little-endian: a strong magenta outline and a red highlight read on light and dark views alike.
    private const uint Outline = 0xFFE0119Du, Highlight = 0xFFE5193Bu;

    public static Task<ViewSnapshotPictures> CreateAsync(byte[]? approvedPng, byte[]? currentPng, SnapshotCompareOptions options, CancellationToken token) =>
        Task.Run(() => Create(approvedPng, currentPng, options, token), token);

    public static ViewSnapshotPictures Create(byte[]? approvedPng, byte[]? currentPng, SnapshotCompareOptions options, CancellationToken token)
    {
        SnapshotImage? approved = null, current = null;
        var problems = new List<string>();
        if (approvedPng is not null)
        {
            try
            {
                approved = SnapshotPng.Decode(approvedPng);
            }
            catch (InvalidDataException exception)
            {
                problems.Add("The approved snapshot could not be read: " + exception.Message);
            }
        }
        if (currentPng is not null)
        {
            try
            {
                current = SnapshotPng.Decode(currentPng);
            }
            catch (InvalidDataException exception)
            {
                problems.Add("The render could not be read: " + exception.Message);
            }
        }
        token.ThrowIfCancellationRequested();
        SnapshotComparison? comparison = approved is not null && current is not null ? SnapshotComparer.Compare(approved, current, options, keepMask: true) : null;
        token.ThrowIfCancellationRequested();

        BitmapSource? differences = null, outlined = current is null ? null : Bitmap(current);
        if (current is not null && comparison is { Difference: SnapshotDifference.Changed, Mask: { } mask })
        {
            outlined = Bitmap(WithOutlines(current.Pixels, current.Width, current.Height, comparison.Regions));
            var faded = new byte[current.Pixels.Length];
            for (int pixel = 0, offset = 0; pixel < mask.Length; pixel++, offset += 4)
            {
                if (mask[pixel] != 0)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(faded.AsSpan(offset, 4), Highlight);
                    continue;
                }
                // Unchanged pixels fade towards white, so that the changes stand out and the layout still shows where they are.
                for (int channel = 0; channel < 3; channel++) faded[offset + channel] = (byte)(255 - (255 - current.Pixels[offset + channel]) / 4);
                faded[offset + 3] = 0xFF;
            }
            differences = Bitmap(WithOutlines(faded, current.Width, current.Height, comparison.Regions));
        }
        return new(approved is null ? null : Bitmap(approved), outlined, differences, comparison, problems.Count == 0 ? null : string.Join(" ", problems));
    }

    private static SnapshotImage WithOutlines(byte[] pixels, int width, int height, IReadOnlyList<SnapshotRegion> regions)
    {
        var copy = (byte[])pixels.Clone();
        foreach (var region in regions)
        {
            // Two pixels just outside the region, so the outline never hides a changed pixel.
            int left = region.X - 2, top = region.Y - 2, right = region.Right + 1, bottom = region.Bottom + 1;
            for (int ring = 0; ring < 2; ring++)
            {
                for (int x = left + ring; x <= right - ring; x++)
                {
                    Set(copy, width, height, x, top + ring);
                    Set(copy, width, height, x, bottom - ring);
                }
                for (int y = top + ring; y <= bottom - ring; y++)
                {
                    Set(copy, width, height, left + ring, y);
                    Set(copy, width, height, right - ring, y);
                }
            }
        }
        return new(width, height, copy);

        static void Set(byte[] target, int width, int height, int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan((y * width + x) * 4, 4), Outline);
        }
    }

    private static BitmapSource Bitmap(SnapshotImage image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Stride);
        bitmap.Freeze();
        return bitmap;
    }
}

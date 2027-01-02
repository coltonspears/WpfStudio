using System.Buffers.Binary;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// Works out how long a bitmap in memory is, from its own header.
/// </summary>
internal static class DibSize
{
    private const int InfoHeader = 40;

    /// <summary>
    /// The length of the header with the colour table behind it.
    /// </summary>
    public static int OfHeaderAndPalette(ReadOnlySpan<byte> dib)
    {
        var header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var bitsPerPixel = BinaryPrimitives.ReadInt16LittleEndian(dib[14..]);
        var used = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        var colours = used == 0 && bitsPerPixel <= 8 ? 1 << bitsPerPixel : used;

        return header + (colours * 4);
    }

    /// <summary>
    /// The length of the whole bitmap, or null when the header makes no sense.
    /// </summary>
    public static int? OfAll(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < InfoHeader || BinaryPrimitives.ReadInt32LittleEndian(dib) != InfoHeader)
        {
            return null;
        }

        var width = (long)BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        var height = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(dib[8..]));
        var bitsPerPixel = BinaryPrimitives.ReadInt16LittleEndian(dib[14..]);
        var pixels = ((width * bitsPerPixel) + 31) / 32 * 4 * height;
        var total = OfHeaderAndPalette(dib) + pixels;

        return width > 0 && total > 0 && total <= dib.Length ? (int)total : null;
    }
}

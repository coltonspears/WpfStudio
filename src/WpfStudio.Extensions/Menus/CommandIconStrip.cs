using System.Buffers.Binary;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A picture with the icons of several commands side by side.
/// </summary>
/// <param name="Set">The set its icons belong to.</param>
/// <param name="Ids">The icons used, by their place in the picture. The first is number 1.</param>
/// <param name="CellWidth">The width of one icon.</param>
/// <param name="CellHeight">The height of one icon.</param>
/// <param name="Bitmap">The picture as Windows stores it in memory: a header and the pixels.</param>
public sealed record CommandIconStrip(Guid Set, IReadOnlyList<int> Ids, int CellWidth, int CellHeight, byte[] Bitmap)
{
    private const int FileHeader = 14;

    /// <summary>
    /// The picture as a <c>.bmp</c> file.
    /// </summary>
    public byte[] ToBitmapFile()
    {
        var file = new byte[FileHeader + Bitmap.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeader + DibSize.OfHeaderAndPalette(Bitmap));
        Bitmap.CopyTo(file, FileHeader);

        return file;
    }
}

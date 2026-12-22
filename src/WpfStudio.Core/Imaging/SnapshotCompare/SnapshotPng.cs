using System.Buffers.Binary;
using System.IO.Compression;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>
/// Reads and writes the PNG files snapshots are kept in, without WPF, so that pictures can be compared on any thread
/// and in tests on any system. Reads 8-bit greyscale, colour, palette and alpha pictures without interlacing, which is
/// what the preview and common tools write; anything else is reported as a format this does not read.
/// </summary>
public static class SnapshotPng
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    /// <summary>The preview renders at most 4096 × 4096; a little room above that, and no more, so a damaged header cannot ask for gigabytes.</summary>
    private const int MaximumSide = 16384;

    public static SnapshotImage Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < Signature.Length || !png[..Signature.Length].SequenceEqual(Signature)) throw Invalid("The file is not a PNG picture.");
        int position = Signature.Length;
        int width = 0, height = 0, colorType = -1;
        byte[]? palette = null, paletteAlpha = null;
        using var compressed = new MemoryStream();
        bool header = false, end = false;
        while (!end)
        {
            if (position + 8 > png.Length) throw Invalid("The PNG picture ends early.");
            int length = BinaryPrimitives.ReadInt32BigEndian(png[position..]);
            var type = png.Slice(position + 4, 4);
            if (length < 0 || position + 12L + length > png.Length) throw Invalid("The PNG picture ends early.");
            var data = png.Slice(position + 8, length);
            position += 12 + length;
            if (type.SequenceEqual("IHDR"u8))
            {
                if (length != 13) throw Invalid("The PNG header is damaged.");
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                int depth = data[8];
                colorType = data[9];
                if (width <= 0 || height <= 0 || width > MaximumSide || height > MaximumSide) throw Invalid("The PNG picture's size is out of range.");
                if (depth != 8 || colorType is not (0 or 2 or 3 or 4 or 6) || data[10] != 0 || data[11] != 0)
                    throw Invalid("This PNG format is not supported: snapshots are 8-bit pictures without interlacing.");
                if (data[12] != 0) throw Invalid("Interlaced PNG pictures are not supported.");
                header = true;
            }
            else if (!header) throw Invalid("The PNG header is missing.");
            else if (type.SequenceEqual("PLTE"u8)) palette = data.ToArray();
            else if (type.SequenceEqual("tRNS"u8)) paletteAlpha = data.ToArray();
            else if (type.SequenceEqual("IDAT"u8)) compressed.Write(data);
            else if (type.SequenceEqual("IEND"u8)) end = true;
        }
        if (colorType == 3 && palette is null) throw Invalid("The PNG palette is missing.");

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int rowBytes = width * channels;
        var raw = new byte[(rowBytes + 1) * height];
        compressed.Position = 0;
        using (var inflater = new ZLibStream(compressed, CompressionMode.Decompress))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int count = inflater.Read(raw, read, raw.Length - read);
                if (count == 0) throw Invalid("The PNG picture's data ends early.");
                read += count;
            }
        }

        Unfilter(raw, rowBytes, height, channels);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int source = y * (rowBytes + 1) + 1, target = y * width * 4;
            for (int x = 0; x < width; x++, target += 4)
            {
                switch (colorType)
                {
                    case 0:
                        {
                            byte g = raw[source++];
                            pixels[target] = g;
                            pixels[target + 1] = g;
                            pixels[target + 2] = g;
                            pixels[target + 3] = 255;
                            break;
                        }
                    case 4:
                        {
                            byte g = raw[source++];
                            pixels[target] = g;
                            pixels[target + 1] = g;
                            pixels[target + 2] = g;
                            pixels[target + 3] = raw[source++];
                            break;
                        }
                    case 2:
                        pixels[target + 2] = raw[source++];
                        pixels[target + 1] = raw[source++];
                        pixels[target] = raw[source++];
                        pixels[target + 3] = 255;
                        break;
                    case 6:
                        pixels[target + 2] = raw[source++];
                        pixels[target + 1] = raw[source++];
                        pixels[target] = raw[source++];
                        pixels[target + 3] = raw[source++];
                        break;
                    default:
                    {
                        int index = raw[source++];
                        if (index * 3 + 2 >= palette!.Length) throw Invalid("The PNG picture uses a colour its palette does not have.");
                        pixels[target + 2] = palette[index * 3];
                        pixels[target + 1] = palette[index * 3 + 1];
                        pixels[target] = palette[index * 3 + 2];
                        pixels[target + 3] = paletteAlpha is not null && index < paletteAlpha.Length ? paletteAlpha[index] : (byte)255;
                        break;
                    }
                }
            }
        }
        return new(width, height, pixels);
    }

    /// <summary>Undoes the per-row prediction PNG compresses with, in place.</summary>
    private static void Unfilter(byte[] raw, int rowBytes, int height, int bytesPerPixel)
    {
        for (int y = 0; y < height; y++)
        {
            int row = y * (rowBytes + 1), data = row + 1, previous = data - (rowBytes + 1);
            byte filter = raw[row];
            switch (filter)
            {
                case 0:
                    break;
                case 1:
                    for (int i = bytesPerPixel; i < rowBytes; i++) raw[data + i] += raw[data + i - bytesPerPixel];
                    break;
                case 2:
                    if (y > 0) for (int i = 0; i < rowBytes; i++) raw[data + i] += raw[previous + i];
                    break;
                case 3:
                    for (int i = 0; i < rowBytes; i++)
                    {
                        int left = i >= bytesPerPixel ? raw[data + i - bytesPerPixel] : 0, up = y > 0 ? raw[previous + i] : 0;
                        raw[data + i] += (byte)((left + up) >> 1);
                    }
                    break;
                case 4:
                    for (int i = 0; i < rowBytes; i++)
                    {
                        int left = i >= bytesPerPixel ? raw[data + i - bytesPerPixel] : 0, up = y > 0 ? raw[previous + i] : 0;
                        int upLeft = y > 0 && i >= bytesPerPixel ? raw[previous + i - bytesPerPixel] : 0;
                        raw[data + i] += Paeth(left, up, upLeft);
                    }
                    break;
                default:
                    throw Invalid("The PNG picture's data is damaged.");
            }
        }
    }

    private static byte Paeth(int left, int up, int upLeft)
    {
        int estimate = left + up - upLeft;
        int toLeft = Math.Abs(estimate - left), toUp = Math.Abs(estimate - up), toUpLeft = Math.Abs(estimate - upLeft);
        return (byte)(toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft);
    }

    /// <summary>Writes an 8-bit colour picture with alpha. The same pixels always give the same bytes.</summary>
    public static byte[] Encode(SnapshotImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int width = image.Width, height = image.Height, rowBytes = width * 4;
        var raw = new byte[(rowBytes + 1) * height];
        var pixels = image.Pixels;
        for (int y = 0; y < height; y++)
        {
            int target = y * (rowBytes + 1) + 1, source = y * rowBytes;
            for (int x = 0; x < width; x++, source += 4, target += 4)
            {
                raw[target] = pixels[source + 2];
                raw[target + 1] = pixels[source + 1];
                raw[target + 2] = pixels[source];
                raw[target + 3] = pixels[source + 3];
            }
        }
        using var deflated = new MemoryStream();
        using (var deflater = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true)) deflater.Write(raw);

        using var output = new MemoryStream();
        output.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        header[10] = 0;
        header[11] = 0;
        header[12] = 0;
        WriteChunk(output, "IHDR"u8, header);
        WriteChunk(output, "IDAT"u8, deflated.GetBuffer().AsSpan(0, (int)deflated.Length));
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(type);
        output.Write(data);
        uint crc = Crc32.Update(Crc32.Update(0xFFFFFFFFu, type), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        output.Write(number);
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private static class Crc32
    {
        private static readonly uint[] Table = Build();

        private static uint[] Build()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        public static uint Update(uint crc, ReadOnlySpan<byte> data)
        {
            foreach (byte value in data) crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
            return crc;
        }
    }
}

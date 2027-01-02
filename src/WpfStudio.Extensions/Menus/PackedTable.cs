using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// Unpacks a menu table. It is packed in chunks of up to 64 KB with Xpress Huffman, which Microsoft describes in [MS-XCA] and
/// Windows unpacks.
/// </summary>
internal static partial class PackedTable
{
    private const ushort XpressHuffman = 4;
    private const int HeaderLength = 20;
    private const int ChunkHeaderLength = 16;
    private const int SupportedVersion = 5;
    private const int MaxSize = 128 * 1024 * 1024;

    /// <summary>
    /// The unpacked table.
    /// </summary>
    /// <exception cref="InvalidCommandTableException">The data is no table, or one of an unknown version.</exception>
    public static byte[] Unpack(ReadOnlySpan<byte> data)
    {
        // A length may stand before the table, depending on where it was stored.
        var start = data[..Math.Min(data.Length, 64)].IndexOf("CFCT"u8);
        if (start < 0 || data.Length < start + HeaderLength)
        {
            throw new InvalidCommandTableException("This isn't a compiled menu table.");
        }

        var table = data[start..];
        var version = BinaryPrimitives.ReadInt32LittleEndian(table[4..]);
        if (version != SupportedVersion)
        {
            throw new InvalidCommandTableException($"The menu table has version {version}, and only {SupportedVersion} can be read.");
        }

        var plainLength = BinaryPrimitives.ReadInt32LittleEndian(table[8..]);
        if (plainLength is <= 0 or > MaxSize)
        {
            throw NewLengthError();
        }

        var plain = new byte[plainLength];
        UnpackChunks(table[HeaderLength..], plain);

        return plain;
    }

    private static void UnpackChunks(ReadOnlySpan<byte> chunks, byte[] plain)
    {
        if (RtlGetCompressionWorkSpaceSize(XpressHuffman, out var workLength, out _) != 0)
        {
            throw NewUnpackError();
        }

        var workSpace = new byte[workLength];
        var filled = 0;
        while (filled < plain.Length)
        {
            if (chunks.Length < ChunkHeaderLength)
            {
                throw NewLengthError();
            }

            var chunkLength = BinaryPrimitives.ReadInt32LittleEndian(chunks[4..]);
            var packedLength = BinaryPrimitives.ReadInt32LittleEndian(chunks[12..]);
            chunks = chunks[ChunkHeaderLength..];
            if (chunkLength <= 0 || chunkLength > plain.Length - filled || packedLength <= 0 || packedLength > chunks.Length)
            {
                throw NewLengthError();
            }

            if (RtlDecompressBufferEx(XpressHuffman, ref plain[filled], chunkLength, in chunks[0], packedLength, out var written, workSpace) != 0
                || written != chunkLength)
            {
                throw NewUnpackError();
            }

            filled += chunkLength;
            chunks = chunks[packedLength..];
        }
    }

    private static InvalidCommandTableException NewLengthError() => new("The menu table's lengths make no sense.");

    private static InvalidCommandTableException NewUnpackError() => new("The menu table can't be unpacked.");

    [LibraryImport("ntdll.dll")]
    private static partial uint RtlGetCompressionWorkSpaceSize(ushort format, out uint workSpace, out uint fragmentWorkSpace);

    [LibraryImport("ntdll.dll")]
    private static partial uint RtlDecompressBufferEx(
        ushort format,
        ref byte plain,
        int plainLength,
        ref readonly byte packed,
        int packedLength,
        out int written,
        [In, Out] byte[] workSpace);
}

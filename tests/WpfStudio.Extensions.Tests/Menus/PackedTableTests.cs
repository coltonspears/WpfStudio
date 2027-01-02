using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Tests.Menus;

public sealed class PackedTableTests
{
    private const ushort XpressHuffman = 4;

    [Theory]
    [InlineData(1_000)]
    [InlineData(0xFFFE)]
    [InlineData(0xFFFE + 1)]
    [InlineData(150_000)]
    public void UnpackGivesEveryChunk(int length)
    {
        var plain = NewPlain(length);

        Assert.Equal(plain, PackedTable.Unpack(Pack(plain)));
    }

    [Fact]
    public void UnpackTableWithoutItsLastChunkSaysItsLengthsAreWrong()
    {
        var packed = Pack(NewPlain(150_000));

        Assert.Throws<InvalidCommandTableException>(() => PackedTable.Unpack(packed.AsSpan(0, packed.Length / 2)));
    }

    private static byte[] NewPlain(int length)
    {
        var random = new Random(3);

        return [.. Enumerable.Range(0, length).Select(position => (byte)(position % 7 == 0 ? random.Next(256) : position / 300))];
    }

    // As the compiler stores a table: a header, then chunks that each have their lengths in front.
    private static byte[] Pack(byte[] plain)
    {
        var header = new byte[20];
        "CFCT"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 5);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), plain.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), header.Length);

        return [.. header, .. plain.Chunk(0xFFFE).SelectMany(PackChunk)];
    }

    private static byte[] PackChunk(byte[] plain)
    {
        Assert.Equal(0u, RtlGetCompressionWorkSpaceSize(XpressHuffman, out var workLength, out _));
        var packed = new byte[plain.Length + 1024];
        Assert.Equal(0u, RtlCompressBuffer(XpressHuffman, plain, plain.Length, packed, packed.Length, 4096, out var packedLength, new byte[workLength]));

        var header = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), plain.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), packedLength);

        return [.. header, .. packed.Take(packedLength)];
    }

    [DllImport("ntdll.dll")]
    private static extern uint RtlGetCompressionWorkSpaceSize(ushort format, out uint workSpace, out uint fragmentWorkSpace);

    [DllImport("ntdll.dll")]
    private static extern uint RtlCompressBuffer(
        ushort format,
        [In] byte[] plain,
        int plainLength,
        [Out] byte[] packed,
        int packedLength,
        int chunkSize,
        out int written,
        [In, Out] byte[] workSpace);
}

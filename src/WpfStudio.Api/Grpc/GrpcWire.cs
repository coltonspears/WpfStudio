using System.Buffers.Binary;

namespace WpfStudio.Api.Grpc;

/// <summary>The protobuf wire types.</summary>
internal enum GrpcWireType { Varint = 0, Fixed64 = 1, LengthDelimited = 2, StartGroup = 3, EndGroup = 4, Fixed32 = 5 }

/// <summary>Writes protobuf's binary encoding into a growing buffer.</summary>
internal sealed class GrpcWireWriter
{
    private byte[] _buffer = new byte[256];

    public int Length { get; private set; }

    public void Tag(int number, GrpcWireType type) => Varint(((ulong)(uint)number << 3) | (uint)type);

    public void Varint(ulong value)
    {
        Ensure(10);
        while (value >= 0x80)
        {
            _buffer[Length++] = (byte)(value | 0x80);
            value >>= 7;
        }
        _buffer[Length++] = (byte)value;
    }

    public void Fixed32(uint value)
    {
        Ensure(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(Length), value);
        Length += 4;
    }

    public void Fixed64(ulong value)
    {
        Ensure(8);
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.AsSpan(Length), value);
        Length += 8;
    }

    public void Bytes(ReadOnlySpan<byte> bytes)
    {
        Varint((ulong)bytes.Length);
        Ensure(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(Length));
        Length += bytes.Length;
    }

    public void Raw(ReadOnlySpan<byte> bytes)
    {
        Ensure(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(Length));
        Length += bytes.Length;
    }

    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, Length);
    public byte[] ToArray() => _buffer.AsSpan(0, Length).ToArray();

    public static ulong ZigZag32(int value) => (uint)((value << 1) ^ (value >> 31));
    public static ulong ZigZag64(long value) => (ulong)((value << 1) ^ (value >> 63));

    private void Ensure(int more)
    {
        if (Length + more <= _buffer.Length) return;
        var size = Math.Max(_buffer.Length * 2, Length + more);
        Array.Resize(ref _buffer, size);
    }
}

/// <summary>Reads protobuf's binary encoding; throws <see cref="GrpcCodecException"/> on bytes that are not valid.</summary>
internal sealed class GrpcWireReader(ReadOnlyMemory<byte> memory)
{
    private readonly ReadOnlyMemory<byte> _memory = memory;
    private int _position;

    public bool AtEnd => _position >= _memory.Length;

    public (int Number, GrpcWireType Type) Tag()
    {
        var tag = Varint();
        var number = tag >> 3;
        var type = (int)(tag & 7);
        if (number is 0 or > 536_870_911 || type > 5) throw Invalid("a field tag is not valid");
        return ((int)number, (GrpcWireType)type);
    }

    public ulong Varint()
    {
        var span = _memory.Span;
        ulong result = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            if (_position >= span.Length) throw Invalid("it ends inside a number");
            var b = span[_position++];
            result |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return result;
        }
        throw Invalid("a number is longer than ten bytes");
    }

    public uint Fixed32()
    {
        if (_position + 4 > _memory.Length) throw Invalid("it ends inside a 32-bit value");
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_memory.Span[_position..]);
        _position += 4;
        return value;
    }

    public ulong Fixed64()
    {
        if (_position + 8 > _memory.Length) throw Invalid("it ends inside a 64-bit value");
        var value = BinaryPrimitives.ReadUInt64LittleEndian(_memory.Span[_position..]);
        _position += 8;
        return value;
    }

    public ReadOnlyMemory<byte> LengthDelimited()
    {
        var length = Varint();
        if (length > (ulong)(_memory.Length - _position)) throw Invalid("a length runs past its end");
        var slice = _memory.Slice(_position, (int)length);
        _position += (int)length;
        return slice;
    }

    /// <summary>The bytes of a group, up to (not including) its end tag; the end tag is consumed.</summary>
    public ReadOnlyMemory<byte> Group(int number, int depth)
    {
        var start = _position;
        while (true)
        {
            if (AtEnd) throw Invalid("a group is not closed");
            var before = _position;
            var (inner, type) = Tag();
            if (type == GrpcWireType.EndGroup)
            {
                if (inner != number) throw Invalid("a group is closed by another's end tag");
                return _memory[start..before];
            }
            Skip(inner, type, depth + 1);
        }
    }

    public void Skip(int number, GrpcWireType type, int depth)
    {
        if (depth > GrpcCodec.MaxDepth) throw Invalid("it nests deeper than " + GrpcCodec.MaxDepth + " levels");
        switch (type)
        {
            case GrpcWireType.Varint:
                Varint();
                break;
            case GrpcWireType.Fixed64:
                Fixed64();
                break;
            case GrpcWireType.LengthDelimited:
                LengthDelimited();
                break;
            case GrpcWireType.StartGroup:
                Group(number, depth);
                break;
            case GrpcWireType.Fixed32:
                Fixed32();
                break;
            default:
                throw Invalid("an end-group tag has no group");
        }
    }

    public static int ZigZag32(uint value) => (int)(value >> 1) ^ -(int)(value & 1);
    public static long ZigZag64(ulong value) => (long)(value >> 1) ^ -(long)(value & 1);

    private static GrpcCodecException Invalid(string why) => new("The message is not valid protobuf: " + why + ".", "");
}

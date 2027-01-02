using System.Buffers.Binary;
using System.Text;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// Reads an unpacked menu table from front to back.
/// </summary>
internal sealed class TableCursor(byte[] data)
{
    /// <summary>
    /// Where the next value starts.
    /// </summary>
    public int Position { get; private set; }

    /// <summary>
    /// Whether this many bytes are left.
    /// </summary>
    public bool HasLeft(int count) => count >= 0 && count <= data.Length - Position;

    /// <summary>
    /// The next two bytes.
    /// </summary>
    public int ReadShort() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    /// <summary>
    /// The next byte.
    /// </summary>
    public int ReadByte() => Take(1)[0];

    /// <summary>
    /// The next four bytes.
    /// </summary>
    public int ReadInt() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    /// <summary>
    /// The next sixteen bytes.
    /// </summary>
    public Guid ReadGuid() => new(Take(16));

    /// <summary>
    /// The next bytes.
    /// </summary>
    public ReadOnlySpan<byte> Take(int count)
    {
        if (!HasLeft(count))
        {
            throw new InvalidCommandTableException("The menu table ends too early.");
        }

        var taken = data.AsSpan(Position, count);
        Position += count;

        return taken;
    }

    /// <summary>
    /// Everything from here on, without moving.
    /// </summary>
    public ReadOnlySpan<byte> Rest() => data.AsSpan(Position);

    /// <summary>
    /// Text whose length, in characters, stands before it.
    /// </summary>
    public string ReadText() => Encoding.Unicode.GetString(Take(ReadShort() * 2));

    /// <summary>
    /// How many records follow. Each needs at least one byte, which bounds what a damaged table can ask for.
    /// </summary>
    public int ReadCount()
    {
        var count = ReadInt();
        if (!HasLeft(count))
        {
            throw new InvalidCommandTableException("The menu table names more entries than it holds.");
        }

        return count;
    }
}

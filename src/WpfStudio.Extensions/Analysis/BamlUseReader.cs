using System.Buffers.Binary;
using System.Text;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Lists the types and members that compiled XAML (BAML) names. Only the records that declare them are read; all others are
/// skipped by their length. The record layout is the one of WPF's published source.
/// </summary>
internal sealed class BamlUseReader
{
    private const byte AssemblyInfo = 28;
    private const byte TypeInfo = 29;
    private const byte TypeSerializerInfo = 30;
    private const byte AttributeInfo = 31;

    // The lengths of the records that have a fixed one. A record that isn't listed writes its length first.
    private static readonly Dictionary<byte, int> FixedLengths = new()
    {
        [1] = 6, [2] = 0, [3] = 3, [4] = 0, [7] = 2, [8] = 0, [9] = 2, [10] = 0, [11] = 2, [12] = 0, [13] = 2, [14] = 0, [26] = 0,
        [33] = 4, [34] = 4, [35] = 6, [37] = 4, [39] = 9, [40] = 9, [41] = 0, [42] = 0, [43] = 0, [44] = 2, [45] = 4, [46] = 2,
        [48] = 3, [49] = 0, [50] = 2, [53] = 8, [54] = 4, [55] = 3, [56] = 4
    };

    private readonly Dictionary<int, string> _assemblies = [];
    private readonly Dictionary<int, BamlType> _types = [];
    private readonly List<ApiUse> _uses = [];

    private BamlUseReader()
    {
    }

    /// <summary>
    /// What the XAML uses from other assemblies than its own.
    /// </summary>
    public static IReadOnlyList<ApiUse> Read(byte[] baml, string ownAssembly)
    {
        var reader = new BamlUseReader();
        try
        {
            reader.ReadAll(baml);
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or EndOfStreamException)
        {
            // Cut short. What was read until here still counts.
        }

        return [.. reader._uses.Where(use => !use.Assembly.Equals(ownAssembly, StringComparison.OrdinalIgnoreCase))];
    }

    private void ReadAll(byte[] baml)
    {
        // A signature with its length before it, then three version numbers of four bytes.
        var position = 4 + BinaryPrimitives.ReadInt32LittleEndian(baml) + 12;
        while (position < baml.Length)
        {
            var kind = baml[position++];
            if (FixedLengths.TryGetValue(kind, out var length))
            {
                position += length;
                continue;
            }

            var start = position;
            var size = ReadLength(baml, ref position);
            if (size <= 0)
            {
                return;
            }

            ReadDeclaration(kind, baml.AsSpan(position, size - (position - start)));
            position = start + size;
        }
    }

    private void ReadDeclaration(byte kind, ReadOnlySpan<byte> record)
    {
        switch (kind)
        {
            case AssemblyInfo:
                _assemblies[ReadId(record)] = ReadText(record[2..]).Split(',').First().Trim();
                break;
            case TypeInfo or TypeSerializerInfo:
                // The upper four bits are marks.
                var type = new BamlType(_assemblies.GetValueOrDefault(ReadId(record[2..]) & 0xFFF, ""), ReadText(record[4..]));
                _types[ReadId(record)] = type;
                Add(type, "");
                break;
            case AttributeInfo:
                if (_types.TryGetValue(ReadId(record[2..]), out var owner))
                {
                    Add(owner, ReadText(record[5..]));
                }

                break;
        }
    }

    private void Add(BamlType type, string member)
    {
        if (type.Assembly.Length > 0)
        {
            _uses.Add(new ApiUse(type.Assembly, type.Name, member, "", member.Length == 0 ? ApiUseKind.Type : ApiUseKind.Name));
        }
    }

    private static int ReadId(ReadOnlySpan<byte> record) => BinaryPrimitives.ReadUInt16LittleEndian(record);

    private static string ReadText(ReadOnlySpan<byte> data)
    {
        var position = 0;
        var length = ReadLength(data, ref position);

        return Encoding.UTF8.GetString(data.Slice(position, length));
    }

    // Seven bits a byte, lowest first. The eighth says that another byte follows.
    private static int ReadLength(ReadOnlySpan<byte> data, ref int position)
    {
        var value = 0;
        var shift = 0;
        byte current;
        do
        {
            current = data[position++];
            value |= (current & 0x7F) << shift;
            shift += 7;
        }
        while ((current & 0x80) != 0 && shift < 35);

        return value;
    }

    private sealed record BamlType(string Assembly, string Name);
}

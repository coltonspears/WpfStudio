using System.Buffers.Binary;
using System.Resources;
using System.Text;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Reads the entries of a compiled <c>.resources</c> file. It looks at the stored bytes only, and never creates an object
/// that the file describes.
/// </summary>
public static class ResourceTable
{
    private const string TextType = "ResourceTypeCode.String";
    private const string BytesType = "ResourceTypeCode.ByteArray";
    private const string StreamType = "ResourceTypeCode.Stream";

    /// <summary>
    /// The entries that hold bytes.
    /// </summary>
    public static IReadOnlyList<EmbeddedResource> ReadBinary(EmbeddedResource resource)
    {
        var entries = new List<EmbeddedResource>();
        ReadEach(resource, (name, type, data) =>
        {
            if (type is BytesType or StreamType && data.Length >= 4)
            {
                var length = BinaryPrimitives.ReadInt32LittleEndian(data);
                entries.Add(new EmbeddedResource(name, data[4..Math.Min(data.Length, 4 + Math.Max(0, length))]));
            }
        });

        return entries;
    }

    /// <summary>
    /// The entries that hold text, by their names.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadText(EmbeddedResource resource)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadEach(resource, (name, type, data) =>
        {
            if (type == TextType)
            {
                using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
                entries[name] = reader.ReadString();
            }
        });

        return entries;
    }

    private static void ReadEach(EmbeddedResource resource, Action<string, string, byte[]> read)
    {
        if (!resource.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var reader = new ResourceReader(new MemoryStream(resource.Content));
            var entries = reader.GetEnumerator();
            while (entries.MoveNext())
            {
                if (entries.Key is string name)
                {
                    reader.GetResourceData(name, out var type, out var data);
                    read(name, type, data);
                }
            }
        }
        catch (Exception error) when (error is ArgumentException or BadImageFormatException or FormatException or IOException or InvalidOperationException or NotSupportedException)
        {
            // A damaged or foreign file has nothing to offer here, and the package may still be fine without it.
        }
    }
}

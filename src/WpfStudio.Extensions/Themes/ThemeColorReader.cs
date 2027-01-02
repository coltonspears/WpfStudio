using System.Text;

namespace WpfStudio.Extensions.Themes;

/// <summary>
/// Reads the colors that a registration file holds as bytes. The form is the one that the MIT-licensed VS Theme Editor
/// of IridiumIO reads and writes.
/// </summary>
internal static class ThemeColorReader
{
    private const byte NoColor = 0;
    private const byte PlainColor = 1;
    private const int CategoryIdLength = 16;

    /// <summary>
    /// Reads one category. Empty when the bytes aren't in the known form, since half a category gives wrong colors.
    /// </summary>
    /// <param name="category">The category's name.</param>
    /// <param name="data">Its bytes.</param>
    public static IReadOnlyList<ThemeColor> Read(string category, byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        try
        {
            var length = reader.ReadInt32();

            // The version of the form.
            _ = reader.ReadInt32();
            var groups = reader.ReadInt32();
            var colors = new List<ThemeColor>();
            for (var group = 0; group < groups; group++)
            {
                reader.ReadBytes(CategoryIdLength);
                var count = reader.ReadInt32();
                for (var index = 0; index < count; index++)
                {
                    colors.Add(ReadColor(category, reader));
                }
            }

            return length == data.Length && stream.Position == stream.Length ? colors : [];
        }
        catch (EndOfStreamException)
        {
            return [];
        }
    }

    private static ThemeColor ReadColor(string category, BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            // Checked before reading, because memory for the whole length is asked for at once.
            throw new EndOfStreamException();
        }

        return new ThemeColor(category, Encoding.UTF8.GetString(reader.ReadBytes(length)))
        {
            Background = ReadValue(reader),
            Foreground = ReadValue(reader)
        };
    }

    private static uint? ReadValue(BinaryReader reader)
    {
        var kind = reader.ReadByte();
        if (kind == NoColor)
        {
            return null;
        }

        uint red = reader.ReadByte();
        uint green = reader.ReadByte();
        uint blue = reader.ReadByte();
        uint alpha = reader.ReadByte();

        // The other kinds name a color of Windows or one that Visual Studio works out.
        return kind == PlainColor ? (alpha << 24) | (red << 16) | (green << 8) | blue : null;
    }
}

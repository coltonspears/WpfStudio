using System.Text;
using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads files with one JSON object per line, which is how most agents write a conversation down. A line that isn't
/// complete, as while the agent writes it, is left out.
/// </summary>
internal static class JsonLines
{
    // A conversation can take hundreds of megabytes; its names stand at the start and at the end.
    private const int EdgeSize = 128 * 1024;

    /// <summary>
    /// Reads the lines at the start and at the end of a file.
    /// </summary>
    public static JsonEdges ReadEdges(string path)
    {
        using var stream = SharedFile.OpenRead(path);
        var length = stream.Length;
        if (length <= EdgeSize * 2)
        {
            var all = Parse(ReadText(stream, 0, (int)length).Split('\n'));

            return new JsonEdges(all, all);
        }

        var head = ReadText(stream, 0, EdgeSize).Split('\n');
        var tail = ReadText(stream, length - EdgeSize, EdgeSize).Split('\n');

        return new JsonEdges(Parse(head.SkipLast(1)), Parse(tail.Skip(1)));
    }

    /// <summary>
    /// Reads every line that holds one of <paramref name="markers"/>. The others are skipped unparsed, which for tool output is most of the file.
    /// </summary>
    public static IEnumerable<JsonElement> ReadAll(string path, IReadOnlyList<string> markers, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(SharedFile.OpenRead(path, FileOptions.SequentialScan, EdgeSize), Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (markers.Any(marker => line.Contains(marker, StringComparison.Ordinal)) && ParseLine(line) is { } element)
            {
                yield return element;
            }
        }
    }

    private static string ReadText(FileStream stream, long start, int length)
    {
        var bytes = new byte[length];
        stream.Position = start;
        var count = stream.ReadAtLeast(bytes, length, throwOnEndOfStream: false);

        return Encoding.UTF8.GetString(bytes, 0, count);
    }

    private static IReadOnlyList<JsonElement> Parse(IEnumerable<string> lines) =>
    [
        .. lines
            .Select(ParseLine)
            .OfType<JsonElement>()
    ];

    private static JsonElement? ParseLine(string line)
    {
        if (!line.StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(line);

            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

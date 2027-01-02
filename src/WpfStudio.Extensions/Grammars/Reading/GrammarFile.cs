using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;

namespace WpfStudio.Extensions.Grammars.Reading;

/// <summary>
/// Reads the files with grammars and with what is known about languages.
/// </summary>
internal static class GrammarFile
{
    private static readonly JsonDocumentOptions s_options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly string[] s_endings = [".json", ".tmlanguage", ".plist"];

    /// <summary>
    /// Finds the files in a folder that could be grammars.
    /// </summary>
    /// <param name="folder">The folder.</param>
    public static IEnumerable<string> FindAll(string folder) => !Directory.Exists(folder)
        ? []
        : Directory
            .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => s_endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Reads a file.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>Null when it can't be read.</returns>
    public static JsonObject? Read(string file)
    {
        try
        {
            var text = File.ReadAllText(file);

            return text.AsSpan().TrimStart().StartsWith("<") ? PropertyList.Read(text) : JsonNode.Parse(text, documentOptions: s_options) as JsonObject;
        }
        catch (Exception error) when (error is JsonException or XmlException or FormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>How the text visualiser shows a string. <see cref="Raw"/> is the literal exactly as the debugger printed it.</summary>
public enum DebugVisualiserTextFormat { Text, Json, Xml, Raw }

/// <summary>
/// The text to show in a format. <paramref name="Error"/> says where JSON or XML stops being valid, with a 1-based line
/// and column; the text is then the original, unformatted, so nothing is lost.
/// </summary>
public sealed record DebugVisualiserFormatted(string Text, string? Error = null, int Line = 0, int Column = 0)
{
    public bool IsValid => Error is null;
}

/// <summary>Detects whether a string holds JSON or XML, and lays either out with indentation.</summary>
public static class DebugVisualiserFormat
{
    private static readonly JsonDocumentOptions JsonReading = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };
    // Keeps non-ASCII text and HTML-sensitive characters as they are written: this is for reading, not for embedding in a page.
    private static readonly JsonWriterOptions JsonWriting = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 256, NewLine = "\n" };

    /// <summary>
    /// The format a string most likely is: JSON when it starts with a brace or bracket and ends with its partner, XML when
    /// it starts with an element or declaration and ends with <c>&gt;</c>, otherwise text. A string that only looks like
    /// one is still picked, so its error is shown rather than hidden; a cut string is judged by its start.
    /// </summary>
    public static DebugVisualiserTextFormat Detect(string text, bool isCut = false)
    {
        var trimmed = text.AsSpan().Trim();
        if (trimmed.Length < 2) return DebugVisualiserTextFormat.Text;
        var first = trimmed[0];
        var last = trimmed[^1];
        if ((first == '{' && (last == '}' || isCut)) || (first == '[' && (last == ']' || isCut)))
            // A bracketed list of words, such as "[Information] started", is text; JSON's first token after the bracket is a value.
            return first == '{' || LooksLikeJsonArray(trimmed) ? DebugVisualiserTextFormat.Json : DebugVisualiserTextFormat.Text;
        if (first == '<' && (last == '>' || isCut) && trimmed.Length > 2 && (char.IsLetter(trimmed[1]) || trimmed[1] is '?' or '!' or '_'))
            return DebugVisualiserTextFormat.Xml;
        return DebugVisualiserTextFormat.Text;
    }

    private static bool LooksLikeJsonArray(ReadOnlySpan<char> text)
    {
        var rest = text[1..].TrimStart();
        if (rest.Length == 0) return false;
        var c = rest[0];
        return c is '{' or '[' or '"' or ']' or '-' || char.IsDigit(c) || rest.StartsWith("true", StringComparison.Ordinal)
            || rest.StartsWith("false", StringComparison.Ordinal) || rest.StartsWith("null", StringComparison.Ordinal);
    }

    /// <summary>The text laid out in the format; text and raw are returned as they are.</summary>
    public static DebugVisualiserFormatted Apply(string text, DebugVisualiserTextFormat format) => format switch
    {
        DebugVisualiserTextFormat.Json => Json(text),
        DebugVisualiserTextFormat.Xml => Xml(text),
        _ => new(text)
    };

    /// <summary>Indented JSON. Comments are dropped; numbers and strings are written exactly as they were.</summary>
    public static DebugVisualiserFormatted Json(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, JsonReading);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, JsonWriting)) document.WriteTo(writer);
            return new(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }
        catch (JsonException ex)
        {
            // The reader counts lines from 0 and positions in bytes of UTF-8; for the ASCII that JSON's structure is
            // made of the byte is the column, and a line with other characters is close enough to point at.
            var line = (int)(ex.LineNumber ?? 0) + 1;
            var column = (int)(ex.BytePositionInLine ?? 0) + 1;
            return new(text, "Not valid JSON at line " + line + ", column " + column + ": " + FirstSentence(ex.Message), line, column);
        }
    }

    /// <summary>
    /// Indented XML. A document type is ignored and never fetched or expanded: this text came from a program being
    /// debugged, and reading it must not reach the network or grow without bound.
    /// </summary>
    public static DebugVisualiserFormatted Xml(string text)
    {
        try
        {
            var reading = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true, ConformanceLevel = ConformanceLevel.Document };
            XDocument document;
            using (var reader = XmlReader.Create(new StringReader(text), reading)) document = XDocument.Load(reader, LoadOptions.SetLineInfo);
            // Lines end in \n whatever the machine, so the same value always reads the same.
            var writing = new XmlWriterSettings { Indent = true, IndentChars = "  ", OmitXmlDeclaration = true, NewLineChars = "\n", NewLineHandling = NewLineHandling.None };
            var output = new StringBuilder(text.Length + text.Length / 4);
            // A writer to a string would declare UTF-16; the declaration the text had is kept instead.
            if (document.Declaration is { } declaration) output.Append("<?xml ").Append(DeclarationText(declaration)).Append("?>\n");
            using (var writer = XmlWriter.Create(output, writing))
                foreach (var node in document.Nodes()) node.WriteTo(writer);
            return new(output.ToString());
        }
        catch (XmlException ex)
        {
            return new(text, "Not valid XML at line " + ex.LineNumber + ", column " + ex.LinePosition + ": " + FirstSentence(ex.Message), ex.LineNumber, ex.LinePosition);
        }
    }

    private static string DeclarationText(XDeclaration declaration)
    {
        var text = new StringBuilder("version=\"").Append(declaration.Version ?? "1.0").Append('"');
        if (!string.IsNullOrEmpty(declaration.Encoding)) text.Append(" encoding=\"").Append(declaration.Encoding).Append('"');
        if (!string.IsNullOrEmpty(declaration.Standalone)) text.Append(" standalone=\"").Append(declaration.Standalone).Append('"');
        return text.ToString();
    }

    // The readers' messages repeat the position in their own words after the first sentence.
    private static string FirstSentence(string message)
    {
        var end = message.IndexOf(". ", StringComparison.Ordinal);
        return (end < 0 ? message : message[..(end + 1)]).Trim();
    }
}

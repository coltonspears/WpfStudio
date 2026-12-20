using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WpfStudio.Api.Testing;

/// <summary>
/// A JSON data file: a list of objects, one per row, whose properties are the columns. Text is used as it is; numbers,
/// true, false and null as their JSON text; a nested object or list as compact JSON, with a warning naming the column.
/// The columns are every property name in the order they first appear; an item without one leaves that variable to
/// the environment.
/// </summary>
internal static class ApiDataRunJson
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const string Example = "[{\"email\": \"ann@example.com\", \"expectedStatus\": 201}]";

    public static ApiDataRunFile Read(string text, string path)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        if (string.IsNullOrWhiteSpace(text)) throw new ApiDataRunFileException(1, "The file is empty. A JSON data file is a list of objects, one per row, such as " + Example + ".");
        var bytes = Encoding.UTF8.GetBytes(text);
        var columns = new List<string>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        var items = new List<(int Line, Dictionary<int, string> Values)>();
        var nested = new List<string>();
        var total = 0;
        var lines = new LineCounter();
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        try
        {
            _ = reader.Read();
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new ApiDataRunFileException(lines.At(bytes, reader.TokenStartIndex), $"A JSON data file is a list of objects, one per row, such as {Example}. This one starts with {Kind(reader.TokenType)}.");
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                var line = lines.At(bytes, reader.TokenStartIndex);
                total++;
                if (reader.TokenType != JsonTokenType.StartObject)
                    throw new ApiDataRunFileException(line, $"Item {total} of the list is {Kind(reader.TokenType)}, not an object. Each item is one row, such as {{\"email\": \"ann@example.com\"}}.");
                using var item = JsonDocument.ParseValue(ref reader);
                // Items past the limit are still read, so a mistake further on is still reported.
                var values = new Dictionary<int, string>();
                foreach (var property in item.RootElement.EnumerateObject())
                {
                    var name = property.Name.Trim();
                    if (name.Length == 0) throw new ApiDataRunFileException(line, $"Item {total} has a property with no name. Each name becomes a variable, such as \"email\".");
                    if (!positions.TryGetValue(name, out var column))
                    {
                        positions[name] = column = columns.Count;
                        columns.Add(name);
                    }
                    values[column] = Text(property.Value, name, nested);
                }
                if (items.Count < ApiDataRunFile.MaxRows) items.Add((line, values));
            }
            // Text after the list is named here rather than in the reader's words; a comment there is still skipped.
            var after = (int)reader.BytesConsumed;
            while (after < bytes.Length && bytes[after] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') after++;
            if (after < bytes.Length && bytes[after] != (byte)'/')
                throw new ApiDataRunFileException(lines.At(bytes, after), "Something follows the end of the list. A JSON data file is one list of objects.");
            _ = reader.Read();
        }
        catch (JsonException exception)
        {
            throw new ApiDataRunFileException((int)(exception.LineNumber ?? 0) + 1, "The JSON is not valid: " + Plain(exception.Message) + " Check for a missing comma, quote or bracket.");
        }

        var rows = new List<ApiDataRunRow>(items.Count);
        foreach (var (line, values) in items)
        {
            var row = new string?[columns.Count];
            foreach (var (column, value) in values) row[column] = value;
            rows.Add(new ApiDataRunRow(rows.Count, line, row));
        }
        var warnings = nested.Select(column => $"The \"{column}\" column holds objects or lists. Each is used as its JSON text, such as {{\"city\":\"Oslo\"}}.").ToList();
        if (total > rows.Count) warnings.Add(ApiDataRunFile.RowsLeftOutWarning(total - rows.Count));
        return new ApiDataRunFile { Path = path, Format = ApiDataRunFormat.Json, Columns = columns, Rows = rows, RowsLeftOut = total - rows.Count, Warnings = warnings };
    }

    private static string Text(JsonElement value, string column, List<string> nested)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString() ?? "";
            case JsonValueKind.Object or JsonValueKind.Array:
                if (!nested.Contains(column)) nested.Add(column);
                return JsonSerializer.Serialize(value, Compact);
            // Numbers keep the text they were written with: 1.50 stays 1.50.
            default:
                return value.GetRawText();
        }
    }

    private static string Kind(JsonTokenType token) => token switch
    {
        JsonTokenType.StartObject => "an object",
        JsonTokenType.StartArray => "a list",
        JsonTokenType.String => "a string",
        JsonTokenType.Number => "a number",
        JsonTokenType.True or JsonTokenType.False => "true or false",
        JsonTokenType.Null => "null",
        _ => "something else",
    };

    // The reader's message ends with where it stopped, which the line number already says.
    private static string Plain(string message)
    {
        var at = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        var plain = (at > 0 ? message[..at] : message).Trim();
        return plain.EndsWith('.') ? plain : plain + ".";
    }

    /// <summary>Line numbers for positions met in order, counted once over the bytes.</summary>
    private sealed class LineCounter
    {
        private long _counted;
        private int _line = 1;

        public int At(byte[] bytes, long position)
        {
            if (position < _counted)
            {
                _counted = 0;
                _line = 1;
            }
            for (; _counted < position && _counted < bytes.LongLength; _counted++)
                if (bytes[_counted] == (byte)'\n') _line++;
            return _line;
        }
    }
}

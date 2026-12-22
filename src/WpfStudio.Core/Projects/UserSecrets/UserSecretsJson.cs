using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>One configuration key and its value, as the configuration system reads it: the key flattened with ':' and the value a string.</summary>
public sealed record UserSecretsPair(string Key, string Value);

/// <summary>
/// The keys of a JSON configuration file (secrets.json, appsettings.json) or why it cannot be read. <see cref="Problem"/> names
/// a line or a key, never a value, so it can be shown anywhere.
/// </summary>
public sealed record UserSecretsParse(IReadOnlyList<UserSecretsPair> Pairs, string? Problem, bool IsNested)
{
    public bool IsValid => Problem is null;
}

/// <summary>
/// Reads and writes JSON configuration the way <c>Microsoft.Extensions.Configuration.Json</c> reads it: comments and trailing
/// commas are allowed, nested objects and arrays become <c>Section:Key</c> and <c>Items:0</c>, numbers and booleans become
/// their text, and keys are compared without regard to case. Writing produces the flat form <c>dotnet user-secrets</c> writes.
/// </summary>
public static class UserSecretsJson
{
    public static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The flattened keys of <paramref name="text"/> in file order; an empty or blank text has none.</summary>
    public static UserSecretsParse Parse(string text, string fileName)
    {
        if (string.IsNullOrWhiteSpace(text.TrimStart('\uFEFF'))) return new([], null, false);
        try
        {
            using var document = JsonDocument.Parse(text.TrimStart('\uFEFF'), ReadOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return new([], $"{fileName} must hold a JSON object at the top, with one property per key.", false);
            var pairs = new List<UserSecretsPair>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nested = false;
            string? duplicate = null;
            void Visit(JsonElement element, string? key)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                    case JsonValueKind.Array:
                        if (key is not null) nested = true;
                        var any = false;
                        if (element.ValueKind == JsonValueKind.Object)
                            foreach (var property in element.EnumerateObject())
                            {
                                any = true;
                                Visit(property.Value, key is null ? property.Name : key + ":" + property.Name);
                            }
                        else
                        {
                            var index = 0;
                            foreach (var item in element.EnumerateArray())
                            {
                                any = true;
                                Visit(item, key + ":" + index++.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            }
                        }
                        // The configuration system keeps an empty section as a key without a value.
                        if (!any && key is not null) Add(key, "");
                        break;
                    default:
                        Add(key ?? "", element.ValueKind switch { JsonValueKind.String => element.GetString() ?? "", JsonValueKind.Null => "", _ => element.ToString() });
                        break;
                }
            }
            void Add(string key, string value)
            {
                if (!seen.Add(key)) duplicate ??= key;
                pairs.Add(new(key, value));
            }
            Visit(document.RootElement, null);
            return duplicate is not null
                ? new([], $"{fileName} has the key '{duplicate}' more than once (keys are compared without regard to case).", nested)
                : new(pairs, null, nested);
        }
        catch (JsonException exception)
        {
            // The parser's own message can quote a character of the file; only the position is passed on.
            var line = exception.LineNumber is { } number ? $" near line {number + 1}" : "";
            return new([], $"{fileName} is not valid JSON{line}.", false);
        }
    }

    /// <summary>The flat form: one string property per key, in the given order, indented by two spaces.</summary>
    public static string Write(IEnumerable<UserSecretsPair> pairs, string newLine = "\n", bool finalNewLine = true)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, NewLine = newLine, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            foreach (var pair in pairs) writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();
        }
        var text = Encoding.UTF8.GetString(buffer.WrittenSpan);
        return finalNewLine ? text + newLine : text;
    }

    /// <summary>The line break the text already uses, so a rewrite keeps it; <paramref name="fallback"/> for a text without one.</summary>
    public static string NewLineOf(string text, string fallback) =>
        text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') ? "\n" : fallback;
}

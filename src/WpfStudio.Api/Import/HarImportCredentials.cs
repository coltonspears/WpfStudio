using System.Buffers;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Import;

/// <summary>
/// Keeps credentials out of an imported collection. A HAR is a recording of a signed-in browser, so its cookies and
/// tokens are live; an Insomnia header can hold one typed in. Such a value is replaced by a <c>{{variable}}</c> and the
/// variable is created empty and secret, so the person fills it in where it is masked and protected, and never sees the
/// recorded value again in the collection, a warning or a name.
/// </summary>
internal sealed class HarImportCredentials
{
    private readonly List<string> _names = [];

    /// <summary>The variables created, in the order first met.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Headers whose whole value is a credential, whatever words their name holds.</summary>
    public static bool IsCredentialHeader(string name) =>
        name.Trim() is var trimmed && (trimmed.Equals("Cookie", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase) || IsCredentialName(trimmed));

    /// <summary>
    /// A header, query parameter, form field or JSON property whose name says it carries a key, token, secret or
    /// password: <c>X-Api-Key</c>, <c>api_key</c>, <c>access_token</c>, <c>client_secret</c>.
    /// </summary>
    public static bool IsCredentialName(string name)
    {
        var plain = new StringBuilder(name.Length);
        foreach (var c in name) if (char.IsAsciiLetterOrDigit(c)) plain.Append(char.ToLowerInvariant(c));
        var text = plain.ToString();
        return text.Contains("apikey", StringComparison.Ordinal) || text.Contains("token", StringComparison.Ordinal) || text.Contains("secret", StringComparison.Ordinal)
            || text.Contains("password", StringComparison.Ordinal) || text.Contains("passwd", StringComparison.Ordinal) || text.Contains("authorization", StringComparison.Ordinal)
            || text.Contains("session", StringComparison.Ordinal);
    }

    /// <summary>
    /// The value to keep for a credential header: <c>Bearer {{authorization}}</c> keeps the scheme word, which is not
    /// secret and says what to fill in; anything else becomes the variable alone. A value that already is only variables
    /// (an Insomnia template) is kept as it is.
    /// </summary>
    public string Header(string name, string value)
    {
        if (IsOnlyVariables(value)) return value;
        var variable = Add(name);
        var trimmed = value.Trim();
        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        if ((name.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Trim().Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase))
            && space is > 0 and <= 20 && trimmed[..space].All(char.IsAsciiLetter) && trimmed[(space + 1)..].Trim().Length > 0)
            return trimmed[..space] + " {{" + variable + "}}";
        return "{{" + variable + "}}";
    }

    /// <summary>The value to keep for a query parameter, form field or JSON property named like a credential.</summary>
    public string Value(string name, string value) => value.Trim().Length == 0 || IsOnlyVariables(value) ? value : "{{" + Add(name) + "}}";

    /// <summary>
    /// A JSON body with credential-named string properties replaced by variables, as in a sign-in form's
    /// <c>{"password": …}</c>. Text that is not JSON, or holds no such property, is returned as it was.
    /// </summary>
    public string JsonBody(string text)
    {
        if (text.Trim().Length == 0) return text;
        // One streaming pass, token by token, so a body of any size is scrubbed without building a tree of it.
        var bytes = Encoding.UTF8.GetBytes(text);
        var output = new ArrayBufferWriter<byte>(bytes.Length + 64);
        var changed = false;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 1024 });
            using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, Encoder = ApiJson.Readable.Encoder, MaxDepth = 1024, SkipValidation = true });
            string? property = null;
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        writer.WriteStartObject();
                        break;
                    case JsonTokenType.EndObject:
                        writer.WriteEndObject();
                        break;
                    case JsonTokenType.StartArray:
                        writer.WriteStartArray();
                        break;
                    case JsonTokenType.EndArray:
                        writer.WriteEndArray();
                        break;
                    case JsonTokenType.PropertyName:
                        property = reader.GetString();
                        writer.WritePropertyName(property!);
                        continue;
                    case JsonTokenType.String:
                        var value = reader.GetString()!;
                        var kept = property is not null && IsCredentialName(property) ? Value(property, value) : value;
                        changed |= kept != value;
                        writer.WriteStringValue(kept);
                        break;
                    // Numbers, true, false and null exactly as written: a large number keeps every digit.
                    default:
                        writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                        break;
                }
                property = null;
            }
        }
        // Not JSON after all: there are no properties to recognise.
        catch (JsonException)
        {
            return text;
        }
        return changed ? Encoding.UTF8.GetString(output.WrittenSpan) : text;
    }

    /// <summary>Adds the empty secret variables to the collection and says which to fill in.</summary>
    public void AddTo(ApiCollection collection, List<string> warnings, string source)
    {
        if (_names.Count == 0) return;
        foreach (var name in _names.Where(name => !collection.Variables.Any(variable => variable.Key == name)))
            collection.Variables.Add(new KeyValue(name, "") { Secret = true, Description = "A credential from the " + source + ": fill it in before sending." });
        warnings.Add($"Credentials in the {source} were not imported. Fill in the secret variable{(_names.Count == 1 ? "" : "s")} {string.Join(", ", _names.Select(name => "{{" + name + "}}"))} in the collection's settings before sending.");
    }

    /// <summary>Takes in variables another reader created, such as those of the entries that were kept.</summary>
    public void Include(IEnumerable<string> variables)
    {
        foreach (var variable in variables) if (!_names.Contains(variable)) _names.Add(variable);
    }

    private string Add(string name)
    {
        var variable = VariableName(name);
        if (!_names.Contains(variable)) _names.Add(variable);
        return variable;
    }

    /// <summary><c>X-Api-Key</c> → <c>xApiKey</c>, <c>access_token</c> → <c>accessToken</c>: a name that reads like the header it stands for.</summary>
    public static string VariableName(string name)
    {
        var builder = new StringBuilder(name.Length);
        var upper = false;
        foreach (var c in name.Trim())
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                upper = builder.Length > 0;
                continue;
            }
            builder.Append(builder.Length == 0 ? char.ToLowerInvariant(c) : upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return builder.Length == 0 ? "credential" : builder.ToString();
    }

    /// <summary>True for text that, once its <c>{{variables}}</c> and a scheme word are taken away, holds nothing.</summary>
    internal static bool IsOnlyVariables(string value)
    {
        var rest = value.Trim();
        // "Bearer {{token}}": the scheme word comes first and is followed by a space.
        var space = rest.IndexOf(' ', StringComparison.Ordinal);
        if (space is > 0 and <= 20 && rest[..space].All(char.IsAsciiLetter)) rest = rest[(space + 1)..];
        var found = false;
        while (rest.IndexOf("{{", StringComparison.Ordinal) is var start and >= 0 && rest.IndexOf("}}", start, StringComparison.Ordinal) is var end and >= 0)
        {
            rest = rest[..start] + rest[(end + 2)..];
            found = true;
        }
        return found && rest.Trim().Length == 0;
    }
}

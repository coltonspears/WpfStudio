using System.Globalization;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>The request as Python with the <c>requests</c> library.</summary>
internal static class PythonSnippet
{
    private static readonly string[] KnownMethods = ["get", "post", "put", "patch", "delete", "head", "options"];

    public static string Generate(RequestSnapshot request)
    {
        var arguments = new List<string>();
        var known = KnownMethods.FirstOrDefault(method => method.Equals(request.Method, StringComparison.OrdinalIgnoreCase));
        if (known is null) arguments.Add(Literal(request.Method));
        arguments.Add(Literal(request.Address.AbsoluteUri));

        // json= sets its own content type, and so do forms and files; a typed Content-Type still goes out and wins.
        var json = request.BodyMode is BodyMode.Json or BodyMode.GraphQL ? TryPythonValue(request.Text) : null;
        var headers = RequestSnippets.Merged(request.AllHeaders(basicAsHeader: false, withContentType: request.HasTextBody && json is null)
            .Where(header => request.BodyMode != BodyMode.Multipart || !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)));
        if (request.BodyMode == BodyMode.File && request.FilePath.Length > 0 && !headers.Exists(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
            headers.Add(new("Content-Type", MediaTypes.ForFile(request.FilePath)));
        if (headers.Count > 0)
        {
            var text = new StringBuilder("headers={\n");
            foreach (var header in headers) text.Append("        ").Append(Literal(header.Key)).Append(": ").Append(Literal(header.Value)).Append(",\n");
            arguments.Add(text.Append("    }").ToString());
        }
        switch (request.BodyMode)
        {
            case BodyMode.Json or BodyMode.GraphQL when json is not null:
                arguments.Add("json=" + json);
                break;
            case BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL:
                // As bytes: requests would send text as Latin-1.
                arguments.Add("data=" + Literal(request.Text) + ".encode(\"utf-8\")");
                break;
            case BodyMode.FormUrlEncoded:
                arguments.Add("data=" + Pairs(request.Form.Select(row => (row.Key, Literal(row.Value)))));
                break;
            case BodyMode.Multipart:
                // (None, value) is how requests sends a plain field in a multipart body.
                arguments.Add("files=" + Pairs(request.Form.Select(row => (row.Key, row.IsFile ? "open(" + Literal(row.Value) + ", \"rb\")" : "(None, " + Literal(row.Value) + ")"))));
                break;
            case BodyMode.File when request.FilePath.Length > 0:
                arguments.Add("data=open(" + Literal(request.FilePath) + ", \"rb\")");
                break;
        }
        if (request.Basic is { } basic) arguments.Add("auth=(" + Literal(basic.UserName) + ", " + Literal(basic.Password) + ")");
        if (!request.VerifyCertificates) arguments.Add("verify=False");
        if (!request.FollowRedirects) arguments.Add("allow_redirects=False");
        if (request.TimeoutSeconds > 0) arguments.Add("timeout=" + request.TimeoutSeconds.ToString(CultureInfo.InvariantCulture));

        var builder = new StringBuilder("import requests\n\nresponse = requests.").Append(known ?? "request").Append("(\n");
        foreach (var argument in arguments) builder.Append("    ").Append(argument).Append(",\n");
        builder.Append(")\nprint(response.status_code)\nprint(response.text)");
        return builder.ToString();
    }

    // A dict reads best, but cannot hold a name twice; a list of pairs can.
    private static string Pairs(IEnumerable<(string Key, string Value)> rows)
    {
        var list = rows.ToList();
        var repeated = list.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count() < list.Count;
        var text = new StringBuilder(repeated ? "[\n" : "{\n");
        foreach (var (key, value) in list) text.Append("        ").Append(repeated ? "(" + Literal(key) + ", " + value + ")" : Literal(key) + ": " + value).Append(",\n");
        return text.Append(repeated ? "    ]" : "    }").ToString();
    }

    /// <summary>A double-quoted string literal. Text outside ASCII stays as it is: Python source is UTF-8.</summary>
    internal static string Literal(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (char.IsControl(c) || c is '\u2028' or '\u2029') builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>
    /// JSON as the Python value that serializes back to it: True, False and None for true, false and null. Null when
    /// requests would send something else: a decimal a float cannot hold, a name written twice, or a body that is
    /// only <c>null</c>, because <c>json=None</c> means no body at all.
    /// </summary>
    private static string? TryPythonValue(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Null || !JsonAsCode.Survives(document.RootElement, integersAreExact: true)) return null;
            var builder = new StringBuilder();
            Write(document.RootElement, builder, 1);
            return builder.ToString();
        }
        catch (JsonException)
        {
            return null;
        }

        static void Write(JsonElement value, StringBuilder builder, int depth)
        {
            var indent = new string(' ', depth * 4);
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    if (!value.EnumerateObject().Any())
                    {
                        builder.Append("{}");
                        break;
                    }
                    builder.Append("{\n");
                    foreach (var property in value.EnumerateObject())
                    {
                        builder.Append(indent).Append("    ").Append(Literal(property.Name)).Append(": ");
                        Write(property.Value, builder, depth + 1);
                        builder.Append(",\n");
                    }
                    builder.Append(indent).Append('}');
                    break;
                case JsonValueKind.Array:
                    if (value.GetArrayLength() == 0)
                    {
                        builder.Append("[]");
                        break;
                    }
                    builder.Append("[\n");
                    foreach (var item in value.EnumerateArray())
                    {
                        builder.Append(indent).Append("    ");
                        Write(item, builder, depth + 1);
                        builder.Append(",\n");
                    }
                    builder.Append(indent).Append(']');
                    break;
                case JsonValueKind.String:
                    builder.Append(Literal(value.GetString() ?? ""));
                    break;
                case JsonValueKind.True:
                    builder.Append("True");
                    break;
                case JsonValueKind.False:
                    builder.Append("False");
                    break;
                case JsonValueKind.Null:
                    builder.Append("None");
                    break;
                default:
                    builder.Append(value.GetRawText());
                    break;
            }
        }
    }
}

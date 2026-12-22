using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>The request as JavaScript's <c>fetch</c>, for a browser console or Node 18 and later.</summary>
internal static class JavaScriptSnippet
{
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Indented = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    public static string Generate(RequestSnapshot request)
    {
        var builder = new StringBuilder();
        var options = new List<string> { "method: " + Literal(request.Method) };
        // A form's and a multipart body's content type are set by fetch from the body itself.
        var headers = request.AllHeaders(basicAsHeader: true, withContentType: request.HasTextBody)
            .Where(header => request.BodyMode != BodyMode.Multipart || !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        if (headers.Count > 0)
        {
            // An object cannot name a header twice; a list of pairs can.
            var repeated = headers.Select(header => header.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() < headers.Count;
            var text = new StringBuilder(repeated ? "headers: [\n" : "headers: {\n");
            foreach (var header in headers)
                text.Append("    ").Append(repeated ? "[" + Literal(header.Key) + ", " + Literal(header.Value) + "]" : Literal(header.Key) + ": " + Literal(header.Value)).Append(",\n");
            options.Add(text.Append(repeated ? "  ]" : "  }").ToString());
        }
        switch (request.BodyMode)
        {
            // As an object where that reads back as the same data, and as the body's own text where it would not.
            case BodyMode.Json or BodyMode.GraphQL when TryIndent(request.Text) is { } json:
                options.Add("body: JSON.stringify(" + json.Replace("\n", "\n  ", StringComparison.Ordinal) + ")");
                break;
            case BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL:
                options.Add("body: " + Literal(request.Text));
                break;
            case BodyMode.FormUrlEncoded:
                var pairs = new StringBuilder("body: new URLSearchParams([\n");
                foreach (var row in request.Form) pairs.Append("    [").Append(Literal(row.Key)).Append(", ").Append(Literal(row.Value)).Append("],\n");
                options.Add(pairs.Append("  ])").ToString());
                break;
            case BodyMode.Multipart:
                builder.Append("const form = new FormData();\n");
                foreach (var row in request.Form)
                {
                    if (row.IsFile) builder.Append("// ").Append(row.Key.ReplaceLineEndings(" ")).Append(": a File or Blob holding ").Append(row.Value.ReplaceLineEndings(" ")).Append("\nform.append(").Append(Literal(row.Key)).Append(", file);\n");
                    else builder.Append("form.append(").Append(Literal(row.Key)).Append(", ").Append(Literal(row.Value)).Append(");\n");
                }
                options.Add("body: form");
                break;
            case BodyMode.File when request.FilePath.Length > 0:
                builder.Append("// file: a File, Blob or ArrayBuffer holding ").Append(request.FilePath.ReplaceLineEndings(" ")).Append('\n');
                options.Add("body: file");
                break;
        }
        if (!request.FollowRedirects) options.Add("redirect: \"manual\"");
        if (!request.VerifyCertificates) builder.Append("// Certificate checking is off for this request in WpfStudio; fetch has no switch for that.\n");
        builder.Append("const response = await fetch(").Append(Literal(request.Address.AbsoluteUri)).Append(", {\n");
        foreach (var option in options) builder.Append("  ").Append(option).Append(",\n");
        builder.Append("});\n");
        builder.Append("if (!response.ok) throw new Error(`HTTP ${response.status}`);\n");
        builder.Append("console.log(await response.text());");
        return builder.ToString();
    }

    /// <summary>A JSON string is a JavaScript string: the same quotes and the same escapes.</summary>
    internal static string Literal(string value) => JsonSerializer.Serialize(value, Relaxed);

    /// <summary>
    /// The JSON as an object literal, or null when JavaScript would send something else: a number a double cannot
    /// hold, a name written twice, or <c>__proto__</c>, which a literal takes as the prototype and not as a property.
    /// </summary>
    private static string? TryIndent(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            if (!JsonAsCode.Survives(document.RootElement, integersAreExact: false, specialName: "__proto__")) return null;
            return JsonSerializer.Serialize(document.RootElement, Indented).ReplaceLineEndings("\n");
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

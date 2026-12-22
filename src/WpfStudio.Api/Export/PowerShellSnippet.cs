using System.Globalization;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>
/// The request as PowerShell: a table of parameters splatted into <c>Invoke-RestMethod</c>, which needs no line
/// continuations and works in Windows PowerShell 5.1 and PowerShell 7 alike, except where a comment says otherwise.
/// </summary>
internal static class PowerShellSnippet
{
    private static readonly string[] KnownMethods = ["Get", "Head", "Post", "Put", "Delete", "Trace", "Options", "Merge", "Patch"];

    public static string Generate(RequestSnapshot request)
    {
        var builder = new StringBuilder();
        var notes = new List<string>();
        var entries = new List<(string Name, string Value)> { ("Uri", Quote(request.Address.AbsoluteUri)) };
        var method = KnownMethods.FirstOrDefault(known => known.Equals(request.Method, StringComparison.OrdinalIgnoreCase));
        if (method is not null) entries.Add(("Method", Quote(method)));
        else
        {
            entries.Add(("CustomMethod", Quote(request.Method)));
            notes.Add("-CustomMethod needs PowerShell 7 or later.");
        }

        // Windows PowerShell refuses Content-Type and User-Agent in -Headers: they have parameters of their own.
        var headers = RequestSnippets.Merged(request.AllHeaders(basicAsHeader: true, withContentType: false)
            .Where(header => !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && !header.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)));
        if (headers.Count > 0)
        {
            var table = new StringBuilder("@{\n");
            foreach (var header in headers) table.Append("        ").Append(Quote(header.Key)).Append(" = ").Append(Quote(header.Value)).Append('\n');
            entries.Add(("Headers", table.Append("    }").ToString()));
        }
        if (request.Headers.LastOrDefault(header => header.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) is { Key: not null } agent) entries.Add(("UserAgent", Quote(agent.Value)));
        if (request.BodyMode != BodyMode.Multipart && request.EffectiveContentType is { } contentType) entries.Add(("ContentType", Quote(contentType)));
        switch (request.BodyMode)
        {
            case BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL:
                // As bytes: Windows PowerShell would send text as ISO-8859-1.
                entries.Add(("Body", "[Text.Encoding]::UTF8.GetBytes(" + Quote(request.Text) + ")"));
                break;
            case BodyMode.FormUrlEncoded:
                entries.Add(("Body", Quote(request.EncodedForm())));
                break;
            case BodyMode.Multipart:
                var form = new StringBuilder("@{\n");
                foreach (var row in request.Form)
                    form.Append("        ").Append(Quote(row.Key)).Append(" = ").Append(row.IsFile ? "Get-Item -LiteralPath " + Quote(row.Value) : Quote(row.Value)).Append('\n');
                entries.Add(("Form", form.Append("    }").ToString()));
                notes.Add("-Form needs PowerShell 7 or later.");
                break;
            case BodyMode.File when request.FilePath.Length > 0:
                entries.Add(("InFile", Quote(request.FilePath)));
                break;
        }
        if (!request.VerifyCertificates)
        {
            entries.Add(("SkipCertificateCheck", "$true"));
            notes.Add("-SkipCertificateCheck needs PowerShell 7 or later. Use it only for a server you trust.");
        }
        if (!request.FollowRedirects) entries.Add(("MaximumRedirection", "0"));
        if (request.TimeoutSeconds is > 0 and not 100) entries.Add(("TimeoutSec", request.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)));

        foreach (var note in notes) builder.Append("# ").Append(note).Append('\n');
        builder.Append("$request = @{\n");
        var width = entries.Max(entry => entry.Name.Length);
        foreach (var (name, value) in entries) builder.Append("    ").Append(name.PadRight(width)).Append(" = ").Append(value).Append('\n');
        builder.Append("}\nInvoke-RestMethod @request");
        return builder.ToString();
    }

    /// <summary>
    /// A single-quoted string, in which nothing is special but the quote, doubled to stand for itself. PowerShell also
    /// takes the typographic single quotes as quotes, so they are doubled too.
    /// </summary>
    internal static string Quote(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('\'');
        foreach (var c in value)
        {
            builder.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B') builder.Append(c);
        }
        return builder.Append('\'').ToString();
    }
}

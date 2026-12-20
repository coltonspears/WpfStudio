using System.Text;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>The command interpreter a curl command is written for: each quotes its arguments and continues its lines differently.</summary>
public enum CurlShell { Bash, Cmd }

/// <summary>The request as a curl command line, with variables filled in, for a terminal or a bug report.</summary>
public static class CurlExporter
{
    public static string Export(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CurlShell shell = CurlShell.Bash) =>
        Export(RequestSnapshot.Create(request, collection, environment), shell);

    public static string Export(RequestSnapshot request, CurlShell shell = CurlShell.Bash)
    {
        Func<string, string> quote = shell == CurlShell.Cmd ? QuoteForCmd : Quote;
        var builder = new StringBuilder("curl");
        StringBuilder Line() => builder.Append(shell == CurlShell.Cmd ? " ^\n  " : " \\\n  ");
        if (request.Method != "GET" || request.BodyMode != BodyMode.None)
            builder.Append(" -X ").Append(IsSafeMethodToken(request.Method) ? request.Method : quote(request.Method));
        builder.Append(' ').Append(quote(request.Address.AbsoluteUri));
        foreach (var header in request.Headers) Line().Append("-H ").Append(quote(header.Key + ": " + header.Value));
        if (request.AuthHeader is { } auth) Line().Append("-H ").Append(quote(auth.Key + ": " + auth.Value));
        if (request.Basic is { } basic) Line().Append("-u ").Append(quote(basic.UserName + ":" + basic.Password));
        // --data-urlencode sets the form's content type itself.
        if (request.HasTextBody && request.ContentType is { } contentType) Line().Append("-H ").Append(quote("Content-Type: " + contentType));
        switch (request.BodyMode)
        {
            case BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL:
                Line().Append("--data-raw ").Append(quote(request.Text));
                break;
            case BodyMode.FormUrlEncoded:
                foreach (var row in request.Form) Line().Append("--data-urlencode ").Append(quote(row.Key + "=" + row.Value));
                break;
            case BodyMode.Multipart:
                // --form-string never reads a file, whatever the value starts with; only rows marked as files upload one.
                foreach (var row in request.Form)
                {
                    if (row.IsFile) Line().Append("-F ").Append(quote(row.Key + "=@" + row.Value));
                    else Line().Append("--form-string ").Append(quote(row.Key + "=" + row.Value));
                }
                break;
            case BodyMode.File when request.FilePath.Length > 0:
                Line().Append("--data-binary ").Append(quote("@" + request.FilePath));
                break;
        }
        if (!request.VerifyCertificates) Line().Append("--insecure");
        if (request.FollowRedirects) Line().Append("--location");
        return builder.ToString();
    }

    private static bool IsSafeMethodToken(string method) =>
        method.Length > 0 && method.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>Single quotes for POSIX shells: nothing inside them is special except the quote itself.</summary>
    internal static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>
    /// An argument for cmd.exe, which passes it through two parsers. First the one in curl's C runtime: the argument goes
    /// in double quotes, a quote inside becomes <c>\"</c>, and backslashes are doubled only where they come before a quote.
    /// Then cmd's own: every character it treats specially, the quotes included, gets a caret, so cmd never enters its
    /// quoted mode, where <c>%NAME%</c> would still expand and carets would stop working. A line break is a caret and two
    /// line breaks: the first continues the line and the second is taken as it is.
    /// </summary>
    internal static string QuoteForCmd(string value)
    {
        var argument = new StringBuilder("\"");
        for (var i = 0; i < value.Length; i++)
        {
            var backslashes = 0;
            while (i < value.Length && value[i] == '\\')
            {
                backslashes++;
                i++;
            }
            if (i == value.Length) argument.Append('\\', backslashes * 2);
            else if (value[i] == '"') argument.Append('\\', backslashes * 2 + 1).Append('"');
            else argument.Append('\\', backslashes).Append(value[i]);
        }
        argument.Append('"');
        var escaped = new StringBuilder(argument.Length + 16);
        for (var i = 0; i < argument.Length; i++)
        {
            var c = argument[i];
            if (c == '\r' && i + 1 < argument.Length && argument[i + 1] == '\n') continue;
            if (c == '\n') escaped.Append("^\n\n");
            else if (c is '(' or ')' or '%' or '!' or '^' or '"' or '<' or '>' or '&' or '|') escaped.Append('^').Append(c);
            else escaped.Append(c);
        }
        return escaped.ToString();
    }
}

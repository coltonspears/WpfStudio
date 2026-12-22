using System.Globalization;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>A request read from a curl command, and what in the command was not carried over.</summary>
public sealed record CurlImport(ApiRequest Request, IReadOnlyList<string> Warnings);

/// <summary>
/// Reads a curl command as browsers' "Copy as cURL" and API documentation write it, for bash, cmd or PowerShell: the
/// lines may be continued with <c>\</c>, <c>^</c> or a backtick, and arguments quoted with <c>'…'</c>, <c>"…"</c> or
/// <c>$'…'</c>. Nothing in the command is run or read: a <c>@file</c> argument becomes a file body or upload by its path,
/// and shell syntax such as <c>$(…)</c> stays text.
/// </summary>
public static class CurlImporter
{
    /// <summary>The longest command read; anything pasted that is longer is not a command someone typed.</summary>
    public const int MaxCharacters = 1024 * 1024;
    private const int MaxArguments = 10_000;

    /// <summary>True when the text looks like a curl command, so pasting it into the address bar can offer to import it.</summary>
    public static bool LooksLikeCurl(string? text)
    {
        var trimmed = (text ?? "").TrimStart();
        if (!trimmed.StartsWith("curl", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = trimmed.AsSpan(4);
        if (rest.StartsWith(".exe", StringComparison.OrdinalIgnoreCase)) rest = rest[4..];
        return rest.Length > 0 && char.IsWhiteSpace(rest[0]);
    }

    /// <exception cref="FormatException">The text is not a curl command with an address.</exception>
    public static CurlImport Parse(string text)
    {
        if (text.Length > MaxCharacters) throw new FormatException($"The command is longer than {MaxCharacters / 1024} KB; a curl command that long is not supported.");
        var arguments = Tokenize(text);
        if (arguments.Count == 0 || !IsCurl(arguments[0])) throw new FormatException("This is not a curl command: it should start with curl.");
        var warnings = new List<string>();
        var request = new ApiRequest { Name = "Imported from curl", Settings = new RequestSettings { FollowRedirects = false } };
        string? method = null, url = null;
        var data = new List<string>();
        var dataIsJson = false;
        string? dataFile = null;
        var urlEncoded = new List<string>();
        var get = false;
        var cookies = new List<string>();
        var ignored = new SortedSet<string>(StringComparer.Ordinal);

        for (var i = 1; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument == "--")
            {
                if (i + 1 < arguments.Count) url ??= arguments[++i];
                continue;
            }
            if (!argument.StartsWith('-') || argument == "-")
            {
                url ??= argument;
                continue;
            }
            // Short options may be combined (-sSL) and take their value attached (-XPOST, -H'Accept: x').
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                for (var j = 1; j < argument.Length; j++)
                {
                    var option = "-" + argument[j];
                    if (!ShortWithValue.Contains(argument[j]))
                    {
                        Flag(option);
                        continue;
                    }
                    var value = j + 1 < argument.Length ? argument[(j + 1)..] : Next(ref i);
                    Option(option, value);
                    break;
                }
                continue;
            }
            var equals = argument.IndexOf('=', StringComparison.Ordinal);
            var name = equals > 0 ? argument[..equals] : argument;
            if (LongWithValue.Contains(name)) Option(name, equals > 0 ? argument[(equals + 1)..] : Next(ref i));
            else Flag(name);
        }

        if (url is null) throw new FormatException("The curl command has no address.");
        if (!url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("{{", StringComparison.Ordinal)) url = "http://" + url;
        var (address, query) = RequestUrl.Split(url);
        request.Url = address;
        request.Query = query;
        request.PathParameters = RequestUrl.SynchronizePathParameters(address, []);
        if (cookies.Count > 0) request.Headers.Add(new KeyValue("Cookie", string.Join("; ", cookies)));

        if (get)
        {
            // -G sends what -d gave as the query string.
            foreach (var pair in data.Concat(urlEncoded.Select(EncodeUrlEncodedArgument))) request.Query.AddRange(RequestUrl.Split("?" + pair).Query);
        }
        else if (request.BodyMode != BodyMode.Multipart && dataFile is not null && data.Count == 0 && urlEncoded.Count == 0)
        {
            request.BodyMode = BodyMode.File;
            request.BodyFilePath = dataFile;
        }
        else if (request.BodyMode != BodyMode.Multipart && (data.Count > 0 || urlEncoded.Count > 0))
        {
            if (dataFile is not null) warnings.Add($"'@{dataFile}' names a file to send with other data; it was left out.");
            // curl labels -d data as a form unless told otherwise, but a JSON body pasted without its header is meant as JSON.
            var looksLikeJson = urlEncoded.Count == 0 && data.Count == 1 && data[0].TrimStart() is { Length: > 0 } first && first[0] is '{' or '[';
            var contentType = request.Headers.LastOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value
                ?? (dataIsJson || looksLikeJson ? "application/json" : "application/x-www-form-urlencoded");
            if (contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            {
                request.BodyMode = BodyMode.FormUrlEncoded;
                foreach (var pair in data.Concat(urlEncoded.Select(EncodeUrlEncodedArgument)).SelectMany(part => part.Split('&', StringSplitOptions.RemoveEmptyEntries)))
                {
                    var at = pair.IndexOf('=', StringComparison.Ordinal);
                    request.Form.Add(at < 0 ? new KeyValue(Decode(pair), "") : new KeyValue(Decode(pair[..at]), Decode(pair[(at + 1)..])));
                }
                // The form's content type is the one the body kind sends; a typed one would only repeat it.
                request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && header.Value.Trim().Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                request.BodyMode = contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ? BodyMode.Json : contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) ? BodyMode.Xml : BodyMode.Text;
                request.Body = string.Join("&", data.Concat(urlEncoded));
                if (request.Headers.Exists(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && header.Value.Trim().Equals(request.BodyMode switch { BodyMode.Json => "application/json", BodyMode.Xml => "application/xml", _ => "text/plain" }, StringComparison.OrdinalIgnoreCase)))
                    request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));
            }
        }
        // curl sends POST when there is a body and no -X; -G and -I keep theirs.
        request.Method = (method ?? (request.BodyMode != BodyMode.None ? "POST" : "GET")).ToUpperInvariant();
        if (ignored.Count > 0) warnings.Add("Ignored: " + string.Join(", ", ignored) + ".");
        request.Name = NameFor(request);
        return new CurlImport(request, warnings);

        string Next(ref int index)
        {
            if (index + 1 >= arguments.Count) throw new FormatException($"'{arguments[index]}' needs a value after it.");
            return arguments[++index];
        }

        void Flag(string option)
        {
            switch (option)
            {
                case "-k" or "--insecure":
                    request.Settings.VerifyCertificates = false;
                    break;
                case "-L" or "--location":
                    request.Settings.FollowRedirects = true;
                    break;
                case "-G" or "--get":
                    get = true;
                    break;
                case "-I" or "--head":
                    method = "HEAD";
                    break;
                // The client asks for compressed bodies and unpacks them itself; nothing else in this list changes what is sent.
                case "--compressed" or "-s" or "--silent" or "-S" or "--show-error" or "-v" or "--verbose" or "-i" or "--include" or "-f" or "--fail" or "-N" or "--no-buffer" or "-#" or "--progress-bar" or "--http1.1" or "--http2" or "--globoff" or "-g":
                    break;
                default:
                    ignored.Add(option);
                    break;
            }
        }

        void Option(string option, string value)
        {
            switch (option)
            {
                case "-X" or "--request":
                    method = value.Trim();
                    break;
                case "--url":
                    url ??= value;
                    break;
                case "-H" or "--header":
                    var colon = value.IndexOf(':', StringComparison.Ordinal);
                    if (colon > 0) request.Headers.Add(new KeyValue(value[..colon].Trim(), value[(colon + 1)..].Trim()));
                    else if (value.TrimEnd().EndsWith(';')) request.Headers.Add(new KeyValue(value.TrimEnd().TrimEnd(';').Trim(), ""));
                    break;
                case "-A" or "--user-agent":
                    request.Headers.Add(new KeyValue("User-Agent", value));
                    break;
                case "-e" or "--referer":
                    request.Headers.Add(new KeyValue("Referer", value));
                    break;
                case "-d" or "--data" or "--data-ascii" or "--data-binary" or "--data-raw":
                    // --data-raw never reads a file; the others do with @file, which becomes a file body by its path.
                    if (option != "--data-raw" && value.StartsWith('@') && value.Length > 1)
                    {
                        if (dataFile is null && data.Count == 0) dataFile = value[1..];
                        else warnings.Add($"'{value}' names a file to send with other data; it was kept as text.");
                        if (dataFile == value[1..]) break;
                    }
                    data.Add(value);
                    break;
                case "--data-urlencode":
                    urlEncoded.Add(value);
                    break;
                case "--json":
                    data.Add(value);
                    dataIsJson = true;
                    if (!request.Headers.Exists(header => header.Key.Equals("Accept", StringComparison.OrdinalIgnoreCase))) request.Headers.Add(new KeyValue("Accept", "application/json"));
                    if (!request.Headers.Exists(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))) request.Headers.Add(new KeyValue("Content-Type", "application/json"));
                    break;
                case "-u" or "--user":
                    var separator = value.IndexOf(':', StringComparison.Ordinal);
                    request.Auth = new ApiAuth { Kind = AuthKind.Basic, UserName = separator < 0 ? value : value[..separator], Password = separator < 0 ? "" : value[(separator + 1)..] };
                    break;
                case "--oauth2-bearer":
                    request.Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = value };
                    break;
                case "-F" or "--form" or "--form-string":
                    request.BodyMode = BodyMode.Multipart;
                    request.Form.Add(FormRow(value, literal: option == "--form-string"));
                    break;
                case "-b" or "--cookie":
                    if (value.Contains('=', StringComparison.Ordinal)) cookies.Add(value.Trim().TrimEnd(';'));
                    else warnings.Add($"The cookie file '{value}' was not read.");
                    break;
                case "-m" or "--max-time":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0) request.Settings.TimeoutSeconds = (int)Math.Ceiling(Math.Min(seconds, int.MaxValue));
                    break;
                case "-x" or "--proxy":
                    warnings.Add("The command's proxy was not carried over; the request uses the proxy in Settings › Network.");
                    break;
                default:
                    ignored.Add(option);
                    break;
            }
        }
    }

    private static readonly HashSet<char> ShortWithValue = ['X', 'H', 'd', 'u', 'F', 'b', 'A', 'e', 'm', 'x', 'o', 'w', 'c', 'E', 'r', 'T', 'U', 'Y', 'y', 'z', 'K', 'C', 'D', 'Q', 'P'];

    private static readonly HashSet<string> LongWithValue = new(StringComparer.Ordinal)
    {
        "--request", "--url", "--header", "--user-agent", "--referer", "--data", "--data-ascii", "--data-binary", "--data-raw", "--data-urlencode", "--json",
        "--user", "--oauth2-bearer", "--form", "--form-string", "--cookie", "--max-time", "--proxy", "--output", "--write-out", "--cookie-jar", "--cert", "--key",
        "--cacert", "--capath", "--connect-timeout", "--retry", "--retry-delay", "--retry-max-time", "--range", "--upload-file", "--proxy-user", "--limit-rate",
        "--max-redirs", "--resolve", "--connect-to", "--interface", "--dump-header", "--config", "--continue-at", "--quote", "--ciphers", "--pass", "--netrc-file",
        "--trace", "--trace-ascii", "--unix-socket", "--abstract-unix-socket", "--aws-sigv4", "--expect100-timeout", "--keepalive-time", "--local-port",
        "--max-filesize", "--speed-limit", "--speed-time", "--time-cond", "--variable", "--expand-url", "--expand-data", "--expand-header",
    };

    private static bool IsCurl(string program)
    {
        var name = program.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        return name.Equals("curl", StringComparison.OrdinalIgnoreCase) || name.Equals("curl.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>name=value</c>, <c>name=@path</c> to upload a file, <c>name=&lt;path</c> for a value read from a file (kept as a
    /// file upload too), with <c>;type=…</c> and <c>;filename=…</c> dropped.
    /// </summary>
    private static KeyValue FormRow(string value, bool literal)
    {
        var equals = value.IndexOf('=', StringComparison.Ordinal);
        var name = equals < 0 ? value : value[..equals];
        var content = equals < 0 ? "" : value[(equals + 1)..];
        if (literal) return new KeyValue(name, content);
        var isFile = content.StartsWith('@') || content.StartsWith('<');
        if (isFile) content = content[1..];
        // A quoted value may hold ';' of its own; only an unquoted one carries parameters.
        if (content.StartsWith('"') && content.IndexOf('"', 1) is var close and > 0) content = content[1..close];
        else if (content.IndexOf(";type=", StringComparison.Ordinal) is var type and >= 0) content = content[..type];
        else if (isFile && content.IndexOf(";filename=", StringComparison.Ordinal) is var file and >= 0) content = content[..file];
        return new KeyValue(name, content) { IsFile = isFile };
    }

    /// <summary>
    /// --data-urlencode's forms: <c>content</c>, <c>=content</c>, <c>name=content</c> (the content is encoded) and
    /// <c>name@file</c>, which reads a file and is kept as its path.
    /// </summary>
    private static string EncodeUrlEncodedArgument(string value)
    {
        var equals = value.IndexOf('=', StringComparison.Ordinal);
        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at > 0 && (equals < 0 || at < equals)) return Uri.EscapeDataString(value[..at]) + "=" + Uri.EscapeDataString("@" + value[(at + 1)..]);
        if (equals < 0) return Uri.EscapeDataString(value);
        if (equals == 0) return Uri.EscapeDataString(value[1..]);
        return value[..equals] + "=" + Uri.EscapeDataString(value[(equals + 1)..]);
    }

    private static string Decode(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    private static string NameFor(ApiRequest request)
    {
        var (_, path, _, _) = RequestUrl.SplitParts(request.Url);
        var last = path.TrimEnd('/');
        last = last[(last.LastIndexOf('/') + 1)..];
        return request.Method + " " + (last.Length > 0 ? last : "/");
    }

    // ------------------------------------------------------------------ splitting the command line

    /// <summary>
    /// Splits a command line into arguments the way the shell it was written for would, without running anything:
    /// bash's quotes and backslashes, cmd's carets, PowerShell's backticks, and line continuations in all three.
    /// </summary>
    internal static List<string> Tokenize(string text)
    {
        // cmd escapes with ^ and PowerShell with `; in bash both are ordinary characters, so the dialect decides.
        var cmd = text.Contains("^\n", StringComparison.Ordinal) || text.Contains("^\r\n", StringComparison.Ordinal) || text.Contains("^\"", StringComparison.Ordinal);
        // cmd reads the line first, taking away its carets; the program then splits what is left by the C runtime's rules.
        if (cmd) text = RemoveCarets(text);
        var powershell = !cmd && (text.Contains("`\n", StringComparison.Ordinal) || text.Contains("`\r\n", StringComparison.Ordinal));
        var arguments = new List<string>();
        var current = new StringBuilder();
        var inArgument = false;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (IsLineContinuation(text, i, cmd, powershell, out var skip))
            {
                i += skip;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (inArgument)
                {
                    Add();
                }
                i++;
                continue;
            }
            inArgument = true;
            if (c == '\'' && !cmd)
            {
                var end = text.IndexOf('\'', i + 1);
                if (end < 0) throw new FormatException("A single quote is never closed.");
                current.Append(text, i + 1, end - i - 1);
                i = end + 1;
                // PowerShell writes a quote inside single quotes as two.
                while (powershell && i < text.Length && text[i] == '\'')
                {
                    var next = text.IndexOf('\'', i + 1);
                    if (next < 0) throw new FormatException("A single quote is never closed.");
                    current.Append('\'').Append(text, i + 1, next - i - 1);
                    i = next + 1;
                }
            }
            else if (c == '$' && !cmd && !powershell && i + 1 < text.Length && text[i + 1] == '\'') i = AnsiC(text, i + 2, current);
            else if (c == '"') i = DoubleQuoted(text, i + 1, current, cmd, powershell);
            else if (c == '\\' && !cmd && !powershell && i + 1 < text.Length)
            {
                current.Append(text[i + 1]);
                i += 2;
            }
            else if (c == '\\' && cmd && i + 1 < text.Length && text[i + 1] == '"')
            {
                current.Append('"');
                i += 2;
            }
            else if (c == '`' && powershell && i + 1 < text.Length)
            {
                current.Append(text[i + 1]);
                i += 2;
            }
            else
            {
                current.Append(c);
                i++;
            }
        }
        if (inArgument) Add();
        return arguments;

        void Add()
        {
            if (arguments.Count >= MaxArguments) throw new FormatException("The command has too many arguments.");
            arguments.Add(current.ToString());
            current.Clear();
            inArgument = false;
        }
    }

    /// <summary>What cmd hands the program: <c>^x</c> becomes <c>x</c>, and a caret at the end of a line joins the next.</summary>
    private static string RemoveCarets(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '^' || i + 1 >= text.Length)
            {
                builder.Append(text[i]);
                continue;
            }
            var j = i + 1;
            while (j < text.Length && text[j] is ' ' or '\t') j++;
            if (j < text.Length && text[j] == '\r') j++;
            if (j < text.Length && text[j] == '\n')
            {
                builder.Append(' ');
                i = j;
                continue;
            }
            builder.Append(text[++i]);
        }
        return builder.ToString();
    }

    private static bool IsLineContinuation(string text, int i, bool cmd, bool powershell, out int length)
    {
        length = 0;
        var c = text[i];
        if (!(c == '\\' && !cmd && !powershell || c == '`' && powershell)) return false;
        var j = i + 1;
        // Spaces after the continuation character are a common copy-and-paste accident.
        while (j < text.Length && text[j] is ' ' or '\t') j++;
        if (j < text.Length && text[j] == '\r') j++;
        if (j >= text.Length || text[j] != '\n') return false;
        length = j + 1 - i;
        return true;
    }

    private static int DoubleQuoted(string text, int i, StringBuilder into, bool cmd, bool powershell)
    {
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"')
            {
                // cmd and PowerShell write a quote inside double quotes as two.
                if ((cmd || powershell) && i + 1 < text.Length && text[i + 1] == '"')
                {
                    into.Append('"');
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (cmd && c == '\\' && i + 1 < text.Length && text[i + 1] == '"')
            {
                into.Append('"');
                i += 2;
                continue;
            }
            if (powershell && c == '`' && i + 1 < text.Length)
            {
                into.Append(text[i + 1] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', var other => other });
                i += 2;
                continue;
            }
            if (!cmd && !powershell && c == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next is '"' or '\\' or '$' or '`')
                {
                    into.Append(next);
                    i += 2;
                    continue;
                }
                if (next == '\n')
                {
                    i += 2;
                    continue;
                }
            }
            into.Append(c);
            i++;
        }
        throw new FormatException("A double quote is never closed.");
    }

    private static int AnsiC(string text, int i, StringBuilder into)
    {
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\'') return i + 1;
            if (c != '\\' || i + 1 >= text.Length)
            {
                into.Append(c);
                i++;
                continue;
            }
            var next = text[i + 1];
            i += 2;
            switch (next)
            {
                case 'n':
                    into.Append('\n');
                    break;
                case 't':
                    into.Append('\t');
                    break;
                case 'r':
                    into.Append('\r');
                    break;
                case 'a':
                    into.Append('\a');
                    break;
                case 'b':
                    into.Append('\b');
                    break;
                case 'e' or 'E':
                    into.Append('\u001b');
                    break;
                case 'f':
                    into.Append('\f');
                    break;
                case 'v':
                    into.Append('\v');
                    break;
                case 'x':
                    i = Hex(text, i, 2, into);
                    break;
                case 'u':
                    i = Hex(text, i, 4, into);
                    break;
                case 'U':
                    i = Hex(text, i, 8, into);
                    break;
                default:
                    into.Append(next);
                    break;
            }
        }
        throw new FormatException("A $'…' string is never closed.");

        static int Hex(string text, int start, int most, StringBuilder into)
        {
            var end = start;
            while (end < text.Length && end - start < most && Uri.IsHexDigit(text[end])) end++;
            if (end == start) return start;
            var code = int.Parse(text.AsSpan(start, end - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (most == 2)
            {
                // \xHH is a byte: consecutive ones spell UTF-8.
                var bytes = new List<byte> { (byte)code };
                while (end + 2 < text.Length && text[end] == '\\' && text[end + 1] == 'x' && Uri.IsHexDigit(text[end + 2]))
                {
                    var next = end + 2;
                    var stop = next;
                    while (stop < text.Length && stop - next < 2 && Uri.IsHexDigit(text[stop])) stop++;
                    bytes.Add(byte.Parse(text.AsSpan(next, stop - next), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    end = stop;
                }
                into.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            }
            else if (code <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF)) into.Append(char.ConvertFromUtf32(code));
            return end;
        }
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>
/// Reads HAR 1.2 files, what a browser's network tab saves with "Save all as HAR", so what a page just did can be sent
/// again: one request per entry, with what the browser adds for itself, its images, scripts and other static files, and
/// repeats left out. Cookies, tokens and keys in the capture are live: they are replaced by empty secret variables
/// (see <see cref="HarImportCredentials"/>). Responses are not kept: a request here has no place for a saved example.
/// </summary>
public static class HarImporter
{
    /// <summary>Larger files are refused: a capture that size is mostly response bodies, which are not kept.</summary>
    public const long MaxBytes = 100L * 1024 * 1024;
    /// <summary>A host with more requests than this gets a folder per first path segment.</summary>
    public const int FolderThreshold = 8;
    private const int MaxNameLength = 60;
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

    // Set by the browser for every request, or describing the connection: sending them again is wrong or pointless.
    private static readonly HashSet<string> BrowserHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Connection", "Accept-Encoding", "Origin", "Referer", "User-Agent", "Priority", "Pragma", "Cache-Control", "Upgrade-Insecure-Requests",
    };

    private static readonly HashSet<string> StaticExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".svg", ".ico", ".bmp", ".woff", ".woff2", ".ttf", ".otf", ".eot", ".css", ".js", ".mjs",
        ".mp4", ".webm", ".mp3", ".ogg", ".wav", ".m4a", ".m4v", ".mov",
    };

    public static bool IsHar(JsonNode? document) => document.Object("log").Array("entries") is not null;

    /// <summary>Reads a HAR file without first turning it into one string. Files over <see cref="MaxBytes"/> are refused before they are read.</summary>
    public static (ApiCollection Collection, IReadOnlyList<string> Warnings) Import(Stream stream, string location)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.CanSeek && stream.Length - stream.Position > MaxBytes) throw TooLarge();
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (copy.Length + read > MaxBytes) throw TooLarge();
                copy.Write(chunk, 0, read);
            }
            copy.Position = 0;
            stream = copy;
        }
        JsonNode? document;
        try
        {
            document = JsonNode.Parse(stream, documentOptions: Lenient);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"The HAR file could not be read near line {(exception.LineNumber ?? 0) + 1}: it may have been cut short or damaged while saving. Save it again from the browser's network tab (Save all as HAR).", exception);
        }
        if (!IsHar(document)) throw new FormatException("This file is not a HAR: it has no log.entries list. Save it from the browser's network tab with Save all as HAR.");
        return Import(document!, location);

        static FormatException TooLarge() => new($"The HAR file is larger than {MaxBytes / (1024 * 1024)} MB. Save a smaller capture: clear the network tab, repeat only what you need, then save again.");
    }

    public static (ApiCollection Collection, IReadOnlyList<string> Warnings) Import(JsonNode document, string location)
    {
        var log = document.Object("log");
        var warnings = new List<string>();
        var entries = new List<HarImportEntry>();
        var malformed = 0;
        foreach (var node in log.Array("entries") ?? [])
        {
            HarImportEntry? entry;
            // One entry another tool wrote oddly does not lose the rest.
            try
            {
                entry = Read(node);
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException or ArgumentException or JsonException)
            {
                entry = null;
            }
            if (entry is null) malformed++;
            else entries.Add(entry);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var (statics, addresses, sockets, duplicates) = (0, 0, 0, 0);
        var kept = new List<HarImportEntry>();
        foreach (var entry in entries)
        {
            switch (entry.Skip)
            {
                case HarImportSkip.Static:
                    statics++;
                    continue;
                case HarImportSkip.Address:
                    addresses++;
                    continue;
                case HarImportSkip.WebSocket:
                    sockets++;
                    continue;
            }
            if (!seen.Add(entry.Identity))
            {
                duplicates++;
                continue;
            }
            kept.Add(entry);
        }
        var leftOut = new List<string>();
        if (statics > 0) leftOut.Add($"{statics} image{Plural(statics)}, font{Plural(statics)}, stylesheet{Plural(statics)}, script{Plural(statics)} or media file{Plural(statics)}");
        if (addresses > 0) leftOut.Add($"{addresses} data: or blob: address{(addresses == 1 ? "" : "es")}");
        if (sockets > 0) leftOut.Add($"{sockets} WebSocket connection{Plural(sockets)}");
        if (duplicates > 0) leftOut.Add($"{duplicates} exact duplicate{Plural(duplicates)}");
        if (kept.Count == 0 && entries.Count > 0)
        {
            kept = entries;
            warnings.Add($"Every entry would have been left out as a static file, a data: or blob: address, a WebSocket or a duplicate, so all {entries.Count} were imported.");
        }
        else if (leftOut.Count > 0) warnings.Add("Left out " + JoinList(leftOut) + ".");
        if (malformed > 0) warnings.Add($"{malformed} entr{(malformed == 1 ? "y" : "ies")} could not be read and {(malformed == 1 ? "was" : "were")} skipped.");

        var collection = new ApiCollection
        {
            Name = CollectionName(log, location),
            Description = log.Object("creator").Text("name") is { Length: > 0 } creator ? $"Recorded by {creator} {log.Object("creator").Text("version")}".TrimEnd() + "." : "",
            Source = new ApiSource { Format = "HAR " + (log.Text("version") is { Length: > 0 and <= 10 } version ? version : "1.2"), Location = location },
        };
        Arrange(collection, kept);

        var credentials = new HarImportCredentials();
        var (dropped, binary, files, userInfo) = (0, 0, 0, 0);
        foreach (var entry in kept)
        {
            credentials.Include(entry.Notes.Credentials);
            dropped += entry.Notes.DroppedHeaders;
            binary += entry.Notes.BinaryBodies;
            files += entry.Notes.Files;
            if (entry.Notes.UserInfo) userInfo++;
        }
        credentials.AddTo(collection, warnings, "capture");
        if (userInfo > 0) warnings.Add($"A user name and password in {userInfo} address{(userInfo == 1 ? " was" : "es were")} removed. Use Basic sign-in in the request's Auth tab instead.");
        if (dropped > 0) warnings.Add($"Left out {dropped} header{Plural(dropped)} the browser sets for itself, such as Host, User-Agent, Referer and sec-*.");
        if (binary > 0) warnings.Add($"{binary} request bod{(binary == 1 ? "y was" : "ies were")} binary and not imported.");
        if (files > 0) warnings.Add($"{files} file{Plural(files)} in multipart bodies {(files == 1 ? "is" : "are")} named but not in the capture: choose {(files == 1 ? "it" : "them")} again in the request's Body tab.");
        return (collection, warnings);
    }

    private static string Plural(int count) => count == 1 ? "" : "s";

    private static string JoinList(List<string> parts) => parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];

    private static string CollectionName(JsonObject? log, string location)
    {
        var title = log.Array("pages")?.OfType<JsonObject>().Select(page => page.Text("title")?.Trim()).FirstOrDefault(text => !string.IsNullOrEmpty(text));
        if (title is not null) return title.Length > 80 ? title[..79] + "…" : title;
        var file = Path.GetFileNameWithoutExtension(location.Replace('\\', '/').Split('/')[^1]);
        return file.Length > 0 ? file : "HAR capture";
    }

    // ------------------------------------------------------------------ one entry

    private static HarImportEntry? Read(JsonNode? node)
    {
        if (node is not JsonObject entry || entry.Object("request") is not { } har) return null;
        var url = har.Text("url")?.Trim();
        var method = har.Text("method")?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(method)) return null;
        var post = har.Object("postData");
        var notes = new HarImportNotes();
        var skip = Classify(entry, har, url);

        var address = WithoutUserInfo(url, notes);
        var (withoutQuery, query) = RequestUrl.Split(address);
        var (origin, path) = Origin(withoutQuery);
        var request = new ApiRequest { Method = method, Url = withoutQuery, Name = method + " " + ShortPath(path) };
        var credentials = new HarImportCredentials();
        foreach (var row in query)
            if (HarImportCredentials.IsCredentialName(Uri.UnescapeDataString(row.Key))) row.Value = credentials.Value(Uri.UnescapeDataString(row.Key), row.Value);
        request.Query = query;
        foreach (var header in (har.Array("headers") ?? []).OfType<JsonObject>())
        {
            var name = header.Text("name")?.Trim() ?? "";
            if (name.Length == 0) continue;
            if (IsBrowserHeader(name))
            {
                notes.DroppedHeaders++;
                continue;
            }
            var value = header.Text("value") ?? "";
            request.Headers.Add(new KeyValue(name, HarImportCredentials.IsCredentialHeader(name) ? credentials.Header(name, value) : value));
        }
        if (post is not null) Body(request, post, credentials, notes);
        notes.Credentials.AddRange(credentials.Names);
        // Two requests are the same only with the same headers as imported: browser noise is gone and credentials are
        // variables by now, so a changed cookie does not make a repeat look new, and another Accept or tenant does.
        var identity = method + " " + url + "\n" + (post.Text("text") ?? string.Join("&", (post.Array("params") ?? []).OfType<JsonObject>().Select(row => row.Text("name") + "=" + row.Text("value") + ";" + row.Text("fileName"))))
            + "\n" + string.Join("\n", request.Headers.OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase).Select(header => header.Key.ToLowerInvariant() + ":" + header.Value));
        return new HarImportEntry(request, skip, identity, origin, path, notes);
    }

    private static HarImportSkip Classify(JsonObject entry, JsonObject har, string url)
    {
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return HarImportSkip.Address;
        var kind = entry.Text("_resourceType")?.Trim().ToLowerInvariant();
        if (kind == "websocket" || url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase) || entry.Array("_webSocketMessages") is not null
            || (har.Array("headers") ?? []).OfType<JsonObject>().Any(header => header.Text("name")?.Trim().Equals("Upgrade", StringComparison.OrdinalIgnoreCase) == true && header.Text("value")?.Trim().Equals("websocket", StringComparison.OrdinalIgnoreCase) == true))
            return HarImportSkip.WebSocket;
        var mime = BaseMime(entry.Object("response").Object("content").Text("mimeType"));
        if (mime.Length > 0 && IsStaticMime(mime)) return HarImportSkip.Static;
        if (kind is { Length: > 0 }) return kind is "image" or "font" or "stylesheet" or "script" or "media" ? HarImportSkip.Static : HarImportSkip.None;
        if (mime.Length > 0) return HarImportSkip.None;
        var (withoutQuery, _) = RequestUrl.Split(url);
        var (_, path) = Origin(withoutQuery);
        return StaticExtensions.Contains(Path.GetExtension(path)) ? HarImportSkip.Static : HarImportSkip.None;
    }

    private static bool IsStaticMime(string mime) =>
        mime.StartsWith("image/", StringComparison.Ordinal) || mime.StartsWith("font/", StringComparison.Ordinal) || mime.StartsWith("audio/", StringComparison.Ordinal) || mime.StartsWith("video/", StringComparison.Ordinal)
        || mime is "text/css" or "text/javascript" or "application/javascript" or "application/x-javascript" or "application/ecmascript" or "text/ecmascript" or "application/vnd.ms-fontobject"
        || mime.StartsWith("application/font-", StringComparison.Ordinal) || mime.StartsWith("application/x-font-", StringComparison.Ordinal);

    private static bool IsBrowserHeader(string name) =>
        name.StartsWith(':') || name.StartsWith("sec-", StringComparison.OrdinalIgnoreCase) || BrowserHeaders.Contains(name);

    internal static string BaseMime(string? mime) => (mime ?? "").Split(';')[0].Trim().ToLowerInvariant();

    private static bool IsTextMime(string mime) =>
        mime.StartsWith("text/", StringComparison.Ordinal) || mime.Contains("json", StringComparison.Ordinal) || mime.Contains("xml", StringComparison.Ordinal) || mime.Contains("javascript", StringComparison.Ordinal)
        || mime.Contains("x-www-form-urlencoded", StringComparison.Ordinal) || mime.Contains("graphql", StringComparison.Ordinal) || mime.Contains("yaml", StringComparison.Ordinal);

    private static void Body(ApiRequest request, JsonObject post, HarImportCredentials credentials, HarImportNotes notes)
    {
        var mime = BaseMime(post.Text("mimeType") ?? request.Headers.FirstOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value);
        if (post.Array("params") is { Count: > 0 } parameters)
        {
            if (mime == "multipart/form-data")
            {
                request.BodyMode = BodyMode.Multipart;
                foreach (var row in parameters.OfType<JsonObject>())
                {
                    var name = row.Text("name") ?? "";
                    if (row.Text("fileName") is { } fileName)
                    {
                        // The file's contents are not in the capture; its name says which one to choose again.
                        request.Form.Add(new KeyValue(name, "") { IsFile = true, Description = "File in the capture: " + Path.GetFileName(fileName) });
                        notes.Files++;
                    }
                    else request.Form.Add(new KeyValue(name, FormValue(name, row.Text("value") ?? "", credentials, decode: false)));
                }
            }
            else
            {
                request.BodyMode = BodyMode.FormUrlEncoded;
                // Browsers record form fields as they were sent, encoded; the form here holds them as typed.
                foreach (var row in parameters.OfType<JsonObject>())
                {
                    var name = Decode(row.Text("name") ?? "");
                    request.Form.Add(new KeyValue(name, FormValue(name, row.Text("value") ?? "", credentials, decode: true)));
                }
            }
            RemoveContentType(request);
            return;
        }
        var text = post.Text("text") ?? "";
        if (string.Equals(post.Text("encoding"), "base64", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsTextMime(mime))
            {
                notes.BinaryBodies++;
                return;
            }
            try
            {
                text = Encoding.UTF8.GetString(Convert.FromBase64String(text));
            }
            catch (FormatException)
            {
                notes.BinaryBodies++;
                return;
            }
        }
        if (text.Length == 0) return;
        if (mime == "application/x-www-form-urlencoded")
        {
            request.BodyMode = BodyMode.FormUrlEncoded;
            foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                var name = Decode(equals < 0 ? pair : pair[..equals]);
                request.Form.Add(new KeyValue(name, FormValue(name, equals < 0 ? "" : pair[(equals + 1)..], credentials, decode: true)));
            }
            RemoveContentType(request);
            return;
        }
        if (mime.Contains("json", StringComparison.Ordinal))
        {
            request.BodyMode = BodyMode.Json;
            request.Body = credentials.JsonBody(text);
        }
        else if (mime.Contains("xml", StringComparison.Ordinal))
        {
            request.BodyMode = BodyMode.Xml;
            request.Body = text;
        }
        // A multipart body recorded only as text keeps its Content-Type header, whose boundary matches the text.
        else
        {
            request.BodyMode = BodyMode.Text;
            request.Body = text;
        }
    }

    private static string FormValue(string name, string value, HarImportCredentials credentials, bool decode)
    {
        var plain = decode ? Decode(value) : value;
        return HarImportCredentials.IsCredentialName(name) ? credentials.Value(name, plain) : plain;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    // The body kind sets it, with a boundary of its own for multipart.
    private static void RemoveContentType(ApiRequest request) =>
        request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));

    private static string WithoutUserInfo(string url, HarImportNotes notes)
    {
        var scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme <= 0) return url;
        var start = scheme + 3;
        var end = url.IndexOfAny(['/', '?', '#'], start);
        if (end < 0) end = url.Length;
        if (end <= start) return url;
        var at = url.LastIndexOf('@', end - 1, end - start);
        if (at < start) return url;
        notes.UserInfo = true;
        return url[..start] + url[(at + 1)..];
    }

    /// <summary><c>https://Host:8443/a/b</c> → (<c>https://host:8443</c>, <c>/a/b</c>).</summary>
    internal static (string Origin, string Path) Origin(string address)
    {
        var scheme = address.IndexOf("://", StringComparison.Ordinal);
        if (scheme <= 0) return ("", address.StartsWith('/') ? address : "/" + address);
        var slash = address.IndexOf('/', scheme + 3);
        var origin = slash < 0 ? address : address[..slash];
        return (origin.ToLowerInvariant(), slash < 0 ? "/" : address[slash..]);
    }

    /// <summary><c>/api/v2/customers/42/orders/7/lines</c> is shortened to <c>/api/…/orders/7/lines</c>, sensibly.</summary>
    internal static string ShortPath(string path)
    {
        if (path.Length <= MaxNameLength) return path;
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var keep = Math.Min(3, segments.Length - 1); keep >= 1; keep--)
        {
            var shortened = "/" + segments[0] + "/…/" + string.Join("/", segments[^keep..]);
            if (shortened.Length <= MaxNameLength) return shortened;
        }
        return path[..(MaxNameLength - 1)] + "…";
    }

    // ------------------------------------------------------------------ structure

    private static void Arrange(ApiCollection collection, List<HarImportEntry> kept)
    {
        var origins = kept.Select(entry => entry.Origin).Distinct(StringComparer.Ordinal).ToList();
        if (origins.Count == 1 && origins[0].Length > 0)
        {
            collection.Variables.Add(new KeyValue("baseUrl", origins[0]) { Description = "The address every request in the capture went to." });
            foreach (var entry in kept) entry.Request.Url = "{{baseUrl}}" + entry.Request.Url[origins[0].Length..];
        }
        if (origins.Count <= 1)
        {
            Place(kept, collection.Folders, collection.Requests);
            return;
        }
        var authorities = origins.Select(Authority).ToList();
        foreach (var origin in origins)
        {
            var authority = Authority(origin);
            // The same host over http and https gets its scheme in the name.
            var folder = new ApiFolder { Name = authority.Length == 0 ? "Other" : authorities.Count(other => other == authority) > 1 ? origin : authority };
            Place(kept.Where(entry => entry.Origin == origin).ToList(), folder.Folders, folder.Requests);
            collection.Folders.Add(folder);
        }

        static string Authority(string origin) => origin.IndexOf("://", StringComparison.Ordinal) is var scheme and >= 0 ? origin[(scheme + 3)..] : origin;
    }

    private static void Place(List<HarImportEntry> entries, List<ApiFolder> folders, List<ApiRequest> requests)
    {
        if (entries.Count <= FolderThreshold)
        {
            requests.AddRange(entries.Select(entry => entry.Request));
            return;
        }
        var bySegment = new Dictionary<string, ApiFolder>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var segment = Uri.UnescapeDataString(entry.Path.TrimStart('/').Split('/')[0]);
            if (segment.Length == 0)
            {
                requests.Add(entry.Request);
                continue;
            }
            if (!bySegment.TryGetValue(segment, out var folder)) folders.Add(bySegment[segment] = folder = new ApiFolder { Name = segment });
            folder.Requests.Add(entry.Request);
        }
    }
}

internal enum HarImportSkip { None, Static, Address, WebSocket }

/// <summary>What reading one entry left behind, counted only when the entry is kept.</summary>
internal sealed class HarImportNotes
{
    public int DroppedHeaders;
    public int BinaryBodies;
    public int Files;
    public bool UserInfo;
    public List<string> Credentials { get; } = [];
}

/// <summary>One entry read: the request, why it would be left out, what makes it a duplicate, and where it went.</summary>
internal sealed record HarImportEntry(ApiRequest Request, HarImportSkip Skip, string Identity, string Origin, string Path, HarImportNotes Notes);

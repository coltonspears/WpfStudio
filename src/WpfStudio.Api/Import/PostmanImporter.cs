using System.Text.Json.Nodes;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>
/// Reads Postman collections (v2.0 and v2.1) and environments, so work saved in Postman comes across: folders, requests,
/// headers, bodies, sign-in and variables. Scripts are Postman's own JavaScript and are never run: the common lines of
/// test scripts become declared tests and captures (see <see cref="PostmanScripts"/>), and the rest is left behind.
/// </summary>
public static class PostmanImporter
{
    public static bool IsCollection(JsonNode? document) =>
        document.Object("info").Text("schema")?.Contains("getpostman.com", StringComparison.OrdinalIgnoreCase) == true || document.Object("info").Text("_postman_id") is not null && document.Array("item") is not null;

    public static bool IsEnvironment(JsonNode? document) =>
        document.Array("values") is not null && (document.Text("_postman_variable_scope") == "environment" || document.Text("name") is not null && document.Array("item") is null && !OpenApiImporter.IsOpenApi(document));

    public static (ApiCollection Collection, IReadOnlyList<string> Warnings) ImportCollection(JsonNode document, string location)
    {
        var warnings = new List<string>();
        var info = document.Object("info");
        var collection = new ApiCollection
        {
            Name = info.Text("name") ?? "Imported collection",
            Description = Description(info?["description"]),
            Source = new ApiSource { Format = "Postman " + (info.Text("schema")?.Contains("v2.0", StringComparison.Ordinal) == true ? "v2.0" : "v2.1"), Location = location },
            Auth = Auth(document.Object("auth"), inheritByDefault: false),
        };
        foreach (var variable in (document.Array("variable") ?? []).OfType<JsonObject>())
            collection.Variables.Add(new KeyValue(variable.Text("key") ?? variable.Text("id") ?? "", variable["value"].AsParameterText(), !variable.Flag("disabled")) { Secret = variable.Text("type") == "secret", Description = Description(variable["description"]) });
        var scripts = new ScriptCount();
        Items(document.Array("item"), collection.Folders, collection.Requests, scripts);
        // Scripts on the collection or a folder run for every request in it; they are not carried over.
        if (document.Array("event") is { Count: > 0 } events) scripts.Skipped += events.Count;
        if (scripts.Checks > 0) warnings.Add($"{scripts.Recognized} of {scripts.Checks} checks in test scripts became tests and captures.");
        if (scripts.Skipped > 0) warnings.Add($"{scripts.Skipped} pre-request, folder or collection script(s) were not imported: scripts are never run here.");
        return (collection, warnings);
    }

    public static ApiEnvironment ImportEnvironment(JsonNode document) => new()
    {
        Name = document.Text("name") ?? "Imported environment",
        Variables = (document.Array("values") ?? []).OfType<JsonObject>()
            .Select(value => new KeyValue(value.Text("key") ?? "", value["value"].AsParameterText(), value["enabled"] is null || value.Flag("enabled")) { Secret = value.Text("type") == "secret" }).ToList(),
    };

    private sealed class ScriptCount
    {
        public int Checks;
        public int Recognized;
        public int Skipped;
    }

    private static void Items(JsonArray? items, List<ApiFolder> folders, List<ApiRequest> requests, ScriptCount scripts)
    {
        foreach (var item in (items ?? []).OfType<JsonObject>())
        {
            if (item.Array("item") is { } children)
            {
                if (item.Array("event") is { Count: > 0 } events) scripts.Skipped += events.Count;
                var folder = new ApiFolder { Name = item.Text("name") ?? "Folder", Description = Description(item["description"]) };
                Items(children, folder.Folders, folder.Requests, scripts);
                folders.Add(folder);
            }
            else if (item["request"] is { } node)
            {
                var request = Request(item.Text("name") ?? "Request", node);
                foreach (var script in (item.Array("event") ?? []).OfType<JsonObject>())
                {
                    var text = Script(script.Object("script")?["exec"]);
                    if (text.Trim().Length == 0) continue;
                    if (script.Text("listen") != "test")
                    {
                        scripts.Skipped++;
                        continue;
                    }
                    var outcome = PostmanScripts.Read(text, request);
                    scripts.Checks += outcome.Total;
                    scripts.Recognized += outcome.Recognized;
                }
                requests.Add(request);
            }
        }
    }

    // exec is a list of lines, or in older exports one string.
    private static string Script(JsonNode? exec) => exec switch
    {
        JsonArray lines => string.Join("\n", lines.Select(line => line?.ToString() ?? "")),
        JsonValue text => text.ToString(),
        _ => "",
    };

    private static ApiRequest Request(string name, JsonNode node)
    {
        // A request can be just its address.
        if (node is JsonValue address) return Address(new ApiRequest { Name = name }, address.ToString(), null);
        var request = new ApiRequest
        {
            Name = name,
            Method = (node.Text("method") ?? "GET").ToUpperInvariant(),
            Description = Description(node["description"]),
            Auth = Auth(node.Object("auth"), inheritByDefault: true),
        };
        var url = node["url"];
        Address(request, url is JsonValue raw ? raw.ToString() : url.Text("raw") ?? Compose(url), url as JsonObject);
        foreach (var header in (node.Array("header") ?? []).OfType<JsonObject>())
            request.Headers.Add(new KeyValue(header.Text("key") ?? "", header.Text("value") ?? "", !header.Flag("disabled")) { Description = Description(header["description"]) });
        Body(request, node.Object("body"));
        return request;
    }

    private static ApiRequest Address(ApiRequest request, string raw, JsonObject? url)
    {
        var (address, query) = RequestUrl.Split(raw);
        request.Url = address;
        // The structured form keeps disabled query rows, which the raw text leaves out.
        if (url.Array("query") is { } rows)
            query = rows.OfType<JsonObject>().Select(row => new KeyValue(row.Text("key") ?? "", row.Text("value") ?? "", !row.Flag("disabled")) { Description = Description(row["description"]) }).ToList();
        request.Query = query;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in (url.Array("variable") ?? []).OfType<JsonObject>())
            if (row.Text("key") is { Length: > 0 } key) values[key] = row["value"].AsParameterText();
        request.PathParameters = RequestUrl.PathParameterNames(address).Select(name => new KeyValue(name, values.GetValueOrDefault(name, ""))).ToList();
        return request;
    }

    private static string Compose(JsonNode? url)
    {
        if (url is not JsonObject obj) return "";
        static string Join(JsonNode? part, string separator) => part switch
        {
            JsonArray array => string.Join(separator, array.Select(segment => segment is JsonObject o ? o.Text("value") : segment?.ToString())),
            JsonValue value => value.ToString(),
            _ => "",
        };
        var protocol = obj.Text("protocol");
        var host = Join(obj["host"], ".");
        var port = obj.Text("port");
        var path = Join(obj["path"], "/");
        return (protocol is null ? "" : protocol + "://") + host + (port is null ? "" : ":" + port) + (path.Length == 0 ? "" : "/" + path.TrimStart('/'));
    }

    private static void Body(ApiRequest request, JsonObject? body)
    {
        if (body is null || body.Flag("disabled")) return;
        switch (body.Text("mode"))
        {
            case "raw":
                request.Body = body.Text("raw") ?? "";
                var language = body.Object("options").Object("raw").Text("language");
                var contentType = request.Headers.FirstOrDefault(header => header.Enabled && header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
                request.BodyMode = language == "json" || contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ? BodyMode.Json
                    : language == "xml" || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) ? BodyMode.Xml : BodyMode.Text;
                break;
            case "urlencoded":
                request.BodyMode = BodyMode.FormUrlEncoded;
                request.Form = Rows(body.Array("urlencoded"));
                break;
            case "formdata":
                request.BodyMode = BodyMode.Multipart;
                request.Form = (body.Array("formdata") ?? []).OfType<JsonObject>().Select(row =>
                {
                    var isFile = row.Text("type") == "file";
                    var value = isFile ? row["src"] is JsonArray sources ? sources.FirstOrDefault()?.ToString() ?? "" : row.Text("src") ?? "" : row.Text("value") ?? "";
                    return new KeyValue(row.Text("key") ?? "", value, !row.Flag("disabled")) { IsFile = isFile, Description = Description(row["description"]) };
                }).ToList();
                break;
            case "file":
                request.BodyMode = BodyMode.File;
                request.BodyFilePath = body.Object("file").Text("src") ?? "";
                break;
            case "graphql":
                request.BodyMode = BodyMode.GraphQL;
                var graphql = body.Object("graphql");
                request.Body = graphql.Text("query") ?? "";
                request.GraphQLVariables = graphql.Text("variables") ?? "";
                // The JSON envelope the body kind sends already says application/json.
                request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && header.Value.Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase));
                break;
        }
    }

    private static List<KeyValue> Rows(JsonArray? rows) =>
        (rows ?? []).OfType<JsonObject>().Select(row => new KeyValue(row.Text("key") ?? "", row.Text("value") ?? "", !row.Flag("disabled")) { Description = Description(row["description"]) }).ToList();

    private static ApiAuth Auth(JsonObject? auth, bool inheritByDefault)
    {
        if (auth is null) return new ApiAuth { Kind = inheritByDefault ? AuthKind.Inherit : AuthKind.None };
        var type = auth.Text("type");
        // v2.1 stores [{ key, value }] lists; v2.0 stored plain objects.
        string Value(string key) => auth[type ?? ""] switch
        {
            JsonArray list => list.OfType<JsonObject>().FirstOrDefault(entry => entry.Text("key") == key)?["value"].AsParameterText() ?? "",
            JsonObject map => map[key].AsParameterText(),
            _ => "",
        };
        return type switch
        {
            "noauth" => new ApiAuth { Kind = AuthKind.None },
            "bearer" => new ApiAuth { Kind = AuthKind.Bearer, Token = Value("token") },
            "basic" => new ApiAuth { Kind = AuthKind.Basic, UserName = Value("username"), Password = Value("password") },
            "apikey" => new ApiAuth { Kind = AuthKind.ApiKey, KeyName = Value("key") is { Length: > 0 } key ? key : "X-API-Key", KeyValue = Value("value"), KeyLocation = Value("in") == "query" ? ApiKeyLocation.Query : ApiKeyLocation.Header },
            "oauth2" => OAuth(Value),
            _ => new ApiAuth { Kind = inheritByDefault ? AuthKind.Inherit : AuthKind.None },
        };
    }

    /// <summary>Postman's OAuth 2.0 settings. A token Postman had obtained is not brought across: it is asked for again here.</summary>
    private static ApiAuth OAuth(Func<string, string> value)
    {
        var grant = value("grant_type") switch
        {
            "client_credentials" => OAuthGrant.ClientCredentials,
            "password_credentials" => OAuthGrant.Password,
            "authorization_code" or "authorization_code_with_pkce" => OAuthGrant.AuthorizationCode,
            _ => (OAuthGrant?)null,
        };
        // Implicit grants and settings without a token endpoint: what is usable is the token itself.
        if (grant is null || value("accessTokenUrl").Length == 0) return new ApiAuth { Kind = AuthKind.Bearer, Token = value("accessToken") };
        var settings = new OAuthSettings
        {
            Grant = grant.Value, TokenUrl = value("accessTokenUrl"), AuthorizationUrl = value("authUrl"), ClientId = value("clientId"), ClientSecret = value("clientSecret"),
            Scopes = value("scope"), UserName = value("username"), Password = value("password"),
            ClientAuthentication = value("client_authentication") == "body" ? OAuthClientAuthentication.Body : OAuthClientAuthentication.BasicHeader,
        };
        if (value("redirect_uri") is { Length: > 0 } redirect && Uri.TryCreate(redirect, UriKind.Absolute, out var uri) && uri.IsLoopback) settings.RedirectUri = redirect;
        return new ApiAuth { Kind = AuthKind.OAuth2, OAuth = settings };
    }

    private static string Description(JsonNode? node) => node switch
    {
        JsonValue value => value.ToString(),
        JsonObject obj => obj.Text("content") ?? "",
        _ => "",
    };
}

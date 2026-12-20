using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>
/// Reads Insomnia exports in format 4 (JSON, "Insomnia v4"): folders at any depth, requests, sign-in and the base
/// environment's variables. Insomnia's <c>{{ _.name }}</c> becomes <c>{{name}}</c>; its <c>{% … %}</c> tags have no
/// counterpart and are left as text. Format 5 (YAML) is recognised and refused.
/// </summary>
public static partial class InsomniaImporter
{
    private const string Export4 = "In Insomnia, export again and choose Insomnia v4 (JSON).";

    /// <summary>A format 4 export, or a format 5 file, which <see cref="Import"/> recognises in order to refuse it.</summary>
    public static bool IsExport(JsonNode? document) =>
        document.Text("_type") == "export" && document.Array("resources") is not null || IsVersion5(document);

    private static bool IsVersion5(JsonNode? document) =>
        document.Text("type") is { } type && type.Contains("insomnia.rest/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One collection, from the first workspace that holds requests. An export that holds only environments gives an
    /// environment instead.
    /// </summary>
    public static (ApiCollection? Collection, ApiEnvironment? Environment, IReadOnlyList<string> Warnings) Import(JsonNode document, string location)
    {
        if (IsVersion5(document)) throw new FormatException("This is an Insomnia v5 (YAML) file, which is not read here. " + Export4);
        if (document["__export_format"].AsParameterText() is var format && format != "4")
            throw new FormatException($"This Insomnia export uses format {(format.Length == 0 ? "(unknown)" : format)}, which is not read here. " + Export4);

        var resources = (document.Array("resources") ?? []).OfType<JsonObject>().ToList();
        var byId = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var resource in resources) if (resource.Text("_id") is { } id) byId.TryAdd(id, resource);
        var children = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            // Without a known parent a resource belongs to the top, which matters only when the file has no workspace.
            var parent = resource.Text("parentId") is { } parentId && byId.ContainsKey(parentId) ? parentId : "";
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
            list.Add(resource);
        }

        var context = new InsomniaImportContext();
        var workspaces = resources.Where(resource => resource.Text("_type") == "workspace").ToList();
        var workspace = workspaces.FirstOrDefault(candidate => HasRequests(candidate.Text("_id") ?? "", children, [])) ?? workspaces.FirstOrDefault();
        var rootId = workspace?.Text("_id") ?? "";
        if (workspaces.Count > 1)
            context.Warnings.Add("The export holds several workspaces; only " + Quote(workspace!.Text("name") ?? "the first") + " was imported. Skipped: "
                + string.Join(", ", workspaces.Where(other => other != workspace).Select(other => Quote(other.Text("name") ?? "(unnamed)"))) + ".");

        var collection = new ApiCollection
        {
            Name = workspace?.Text("name") is { Length: > 0 } name ? name : Path.GetFileNameWithoutExtension(location.Replace('\\', '/').Split('/')[^1]) is { Length: > 0 } file ? file : "Insomnia import",
            Description = workspace?.Text("description") ?? "",
            Source = new ApiSource { Format = "Insomnia v4", Location = location },
        };

        // The base environment belongs to the workspace; its sub-environments belong to it.
        var environments = Children(children, rootId).Where(resource => resource.Text("_type") == "environment").ToList();
        var baseEnvironment = environments.FirstOrDefault();
        if (baseEnvironment is not null)
            foreach (var variable in context.Variables(baseEnvironment["data"], false)) collection.Variables.Add(variable);
        var subEnvironments = baseEnvironment?.Text("_id") is { } baseId
            ? Children(children, baseId).Where(resource => resource.Text("_type") == "environment").Select(resource => new ApiEnvironment
            {
                Name = resource.Text("name") ?? "Environment",
                Variables = context.Variables(resource["data"], resource.Flag("isPrivate")),
            }).ToList()
            : [];

        var visited = new HashSet<string>(StringComparer.Ordinal) { rootId };
        Walk(rootId, children, collection.Folders, collection.Requests, collection, null, context, visited);
        var requestCount = collection.AllRequests().Count();

        if (requestCount == 0 && collection.Folders.Count == 0 && (subEnvironments.Count > 0 || collection.Variables.Count > 0))
        {
            // Only environments: what an import can carry without a collection is one environment.
            var environment = subEnvironments.FirstOrDefault() ?? new ApiEnvironment { Name = baseEnvironment?.Text("name") ?? "Insomnia environment" };
            foreach (var variable in collection.Variables.Where(variable => !environment.Variables.Any(other => other.Key == variable.Key))) environment.Variables.Add(variable);
            if (subEnvironments.Count > 1) context.Warnings.Add("Only the environment " + Quote(environment.Name) + " was imported; skipped: " + string.Join(", ", subEnvironments.Skip(1).Select(other => Quote(other.Name))) + ".");
            return (null, environment, context.Warnings);
        }
        if (subEnvironments.Count > 0)
            context.Warnings.Add($"The environment{(subEnvironments.Count == 1 ? "" : "s")} {string.Join(", ", subEnvironments.Select(environment => Quote(environment.Name)))} {(subEnvironments.Count == 1 ? "was" : "were")} not imported: an import brings one collection. The base environment's variables are the collection's variables; add the others under Environments.");
        if (requestCount == 0) context.Warnings.Add("The export holds no requests.");
        context.Finish(collection);
        return (collection, null, context.Warnings);
    }

    private static string Quote(string name) => "\u201C" + name + "\u201D";

    private static IEnumerable<JsonObject> Children(Dictionary<string, List<JsonObject>> children, string parentId) =>
        (children.GetValueOrDefault(parentId) ?? [])
            .Select((resource, index) => (resource, index))
            .OrderBy(pair => SortKey(pair.resource)).ThenBy(pair => pair.index)
            .Select(pair => pair.resource);

    private static double SortKey(JsonObject resource) =>
        resource["metaSortKey"] is JsonValue value && value.TryGetValue<double>(out var key) && double.IsFinite(key) ? key : 0;

    private static bool HasRequests(string id, Dictionary<string, List<JsonObject>> children, HashSet<string> visited)
    {
        if (!visited.Add(id)) return false;
        foreach (var child in children.GetValueOrDefault(id) ?? [])
        {
            if (child.Text("_type") == "request") return true;
            if (child.Text("_type") == "request_group" && HasRequests(child.Text("_id") ?? "", children, visited)) return true;
        }
        return false;
    }

    private static void Walk(string parentId, Dictionary<string, List<JsonObject>> children, List<ApiFolder> folders, List<ApiRequest> requests, ApiCollection collection, ApiAuth? folderAuth, InsomniaImportContext context, HashSet<string> visited)
    {
        foreach (var resource in Children(children, parentId))
        {
            var id = resource.Text("_id") ?? "";
            switch (resource.Text("_type"))
            {
                case "request_group":
                    if (!visited.Add(id)) continue;
                    var folder = new ApiFolder { Name = resource.Text("name") ?? "Folder", Description = resource.Text("description") ?? "" };
                    context.FolderVariables(resource["environment"], collection);
                    // Folders have no sign-in of their own here: requests that inherit get the folder's.
                    var auth = resource.Object("authentication") is { Count: > 0 } own ? context.Auth(own, folder.Name) : null;
                    Walk(id, children, folder.Folders, folder.Requests, collection, auth is null or { Kind: AuthKind.Inherit } ? folderAuth : auth, context, visited);
                    folders.Add(folder);
                    break;
                case "request":
                    var request = context.Request(resource);
                    if (request.Auth.Kind == AuthKind.Inherit && folderAuth is not null) request.Auth = ApiJson.Clone(folderAuth);
                    requests.Add(request);
                    break;
                case "grpc_request" or "websocket_request":
                    context.Unsupported.Add(resource.Text("name") ?? "Request");
                    break;
            }
        }
    }

    [GeneratedRegex(@"\{\{\s*(?:_\.)?([A-Za-z0-9_$][A-Za-z0-9_$.\-]*)\s*\}\}", RegexOptions.CultureInvariant)]
    internal static partial Regex Variable();

    [GeneratedRegex(@"\{%.*?%\}", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    internal static partial Regex Tag();
}

/// <summary>What reading one export collects on the way: warnings, credentials replaced, tags left as text.</summary>
internal sealed class InsomniaImportContext
{
    public List<string> Warnings { get; } = [];
    public List<string> Unsupported { get; } = [];
    private readonly HarImportCredentials _credentials = new();
    private readonly List<string> _taggedRequests = [];
    private readonly List<string> _unsupportedAuth = [];
    private int _tags;
    private int _folderVariables;
    private string? _current;

    /// <summary><c>{{ _.name }}</c> and <c>{{ name }}</c> become <c>{{name}}</c>; <c>{% … %}</c> tags stay and are counted.</summary>
    public string Template(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var tags = InsomniaImporter.Tag().Count(text);
        if (tags > 0)
        {
            _tags += tags;
            if (_current is not null && !_taggedRequests.Contains(_current)) _taggedRequests.Add(_current);
        }
        return text.Contains("{{", StringComparison.Ordinal) ? InsomniaImporter.Variable().Replace(text, "{{$1}}") : text;
    }

    public ApiRequest Request(JsonObject resource)
    {
        var name = resource.Text("name") ?? "Request";
        _current = name;
        var request = new ApiRequest { Name = name, Method = (resource.Text("method") ?? "GET").Trim().ToUpperInvariant(), Description = resource.Text("description") ?? "" };
        var (address, query) = RequestUrl.Split(Template(resource.Text("url")));
        request.Url = address;
        foreach (var row in (resource.Array("parameters") ?? []).OfType<JsonObject>())
            query.Add(new KeyValue(Template(row.Text("name")), Template(row.Text("value")), !row.Flag("disabled")) { Description = row.Text("description") ?? "" });
        foreach (var row in query.Where(row => HarImportCredentials.IsCredentialName(row.Key))) row.Value = _credentials.Value(row.Key, row.Value);
        request.Query = query;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in (resource.Array("pathParameters") ?? []).OfType<JsonObject>())
            if (row.Text("name") is { Length: > 0 } key) values[key] = Template(row.Text("value"));
        request.PathParameters = RequestUrl.PathParameterNames(address).Select(parameter => new KeyValue(parameter, values.GetValueOrDefault(parameter, ""))).ToList();
        foreach (var row in (resource.Array("headers") ?? []).OfType<JsonObject>())
        {
            var header = Template(row.Text("name"));
            if (header.Trim().Length == 0) continue;
            var value = Template(row.Text("value"));
            request.Headers.Add(new KeyValue(header, HarImportCredentials.IsCredentialHeader(header) ? _credentials.Header(header, value) : value, !row.Flag("disabled")) { Description = row.Text("description") ?? "" });
        }
        Body(request, resource.Object("body"));
        request.Auth = resource.Object("authentication") is { Count: > 0 } auth ? Auth(auth, name) : new ApiAuth { Kind = AuthKind.Inherit };
        _current = null;
        return request;
    }

    private void Body(ApiRequest request, JsonObject? body)
    {
        if (body is null || body.Count == 0) return;
        var mime = HarImporter.BaseMime(body.Text("mimeType"));
        if (body.Array("params") is { } parameters && (mime is "multipart/form-data" or "application/x-www-form-urlencoded" || parameters.Count > 0))
        {
            request.BodyMode = mime == "multipart/form-data" ? BodyMode.Multipart : BodyMode.FormUrlEncoded;
            foreach (var row in parameters.OfType<JsonObject>())
            {
                var key = Template(row.Text("name"));
                var isFile = request.BodyMode == BodyMode.Multipart && row.Text("type") == "file";
                var value = isFile ? row.Text("fileName") ?? "" : Template(row.Text("value"));
                if (!isFile && HarImportCredentials.IsCredentialName(key)) value = _credentials.Value(key, value);
                request.Form.Add(new KeyValue(key, value, !row.Flag("disabled")) { IsFile = isFile, Description = row.Text("description") ?? "" });
            }
            // The body kind sets the Content-Type, with a boundary of its own for multipart.
            request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));
            return;
        }
        if (body.Text("fileName") is { Length: > 0 } file)
        {
            request.BodyMode = BodyMode.File;
            request.BodyFilePath = file;
            return;
        }
        var text = Template(body.Text("text"));
        if (text.Length == 0) return;
        // GraphQL bodies are the JSON envelope Insomnia sends: query and variables.
        request.BodyMode = mime.Contains("json", StringComparison.Ordinal) || mime.Contains("graphql", StringComparison.Ordinal) ? BodyMode.Json
            : mime.Contains("xml", StringComparison.Ordinal) ? BodyMode.Xml : BodyMode.Text;
        request.Body = request.BodyMode == BodyMode.Json ? _credentials.JsonBody(text) : text;
        // A body kind sends its own default type: text/yaml would go out as text/plain, a vendor JSON type as
        // application/json. A header keeps the type Insomnia sent, unless one is typed already. GraphQL goes out as JSON.
        var defaultType = request.BodyMode switch { BodyMode.Json => "application/json", BodyMode.Xml => "application/xml", _ => "text/plain" };
        if (mime.Length > 0 && mime != defaultType && !mime.Contains("graphql", StringComparison.Ordinal)
            && !request.Headers.Any(header => header.Enabled && header.Key.Trim().Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
            request.Headers.Add(new KeyValue("Content-Type", body.Text("mimeType")!.Trim()));
    }

    /// <summary>
    /// Insomnia's sign-in kinds onto the ones here, as the Postman importer maps the same kinds: credentials typed in go
    /// where sign-in credentials always go, protected on disk and left out of exports.
    /// </summary>
    public ApiAuth Auth(JsonObject auth, string owner)
    {
        if (auth.Flag("disabled")) return new ApiAuth { Kind = AuthKind.None };
        string Value(string key) => Template(auth[key].AsParameterText());
        var type = auth.Text("type") ?? "";
        switch (type)
        {
            case "none":
                return new ApiAuth { Kind = AuthKind.None };
            case "inherit":
                return new ApiAuth { Kind = AuthKind.Inherit };
            case "bearer":
                if (Value("prefix").Trim() is { Length: > 0 } prefix && !prefix.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) _unsupportedAuth.Add($"the prefix {prefix} ({owner}), sent as Bearer");
                return new ApiAuth { Kind = AuthKind.Bearer, Token = Value("token") };
            case "basic":
                return new ApiAuth { Kind = AuthKind.Basic, UserName = Value("username"), Password = Value("password") };
            case "apikey":
                if (auth.Text("addTo") == "cookie")
                {
                    _unsupportedAuth.Add($"API key in a cookie ({owner})");
                    return new ApiAuth { Kind = AuthKind.None };
                }
                return new ApiAuth { Kind = AuthKind.ApiKey, KeyName = Value("key") is { Length: > 0 } key ? key : "X-API-Key", KeyValue = Value("value"), KeyLocation = auth.Text("addTo") == "queryParams" ? ApiKeyLocation.Query : ApiKeyLocation.Header };
            case "oauth2":
                return OAuth(Value, owner);
            default:
                _unsupportedAuth.Add($"{(type.Length == 0 ? "unknown" : type)} ({owner})");
                return new ApiAuth { Kind = AuthKind.None };
        }
    }

    private ApiAuth OAuth(Func<string, string> value, string owner)
    {
        var grant = value("grantType") switch
        {
            "client_credentials" => OAuthGrant.ClientCredentials,
            "password" => OAuthGrant.Password,
            "authorization_code" => OAuthGrant.AuthorizationCode,
            _ => (OAuthGrant?)null,
        };
        // An implicit grant, or one without a token address: the token has to be pasted in as a bearer token.
        if (grant is null || value("accessTokenUrl").Length == 0)
        {
            _unsupportedAuth.Add($"OAuth 2.0 {(value("grantType") is { Length: > 0 } kind ? kind : "")} ({owner}), imported as a bearer token to fill in".Replace("  ", " ", StringComparison.Ordinal));
            return new ApiAuth { Kind = AuthKind.Bearer };
        }
        var settings = new OAuthSettings
        {
            Grant = grant.Value, TokenUrl = value("accessTokenUrl"), AuthorizationUrl = value("authorizationUrl"), ClientId = value("clientId"), ClientSecret = value("clientSecret"),
            Scopes = value("scope"), Audience = value("audience"), UserName = value("username"), Password = value("password"),
            ClientAuthentication = value("credentialsInBody") == "true" ? OAuthClientAuthentication.Body : OAuthClientAuthentication.BasicHeader,
        };
        if (value("redirectUrl") is { Length: > 0 } redirect && Uri.TryCreate(redirect, UriKind.Absolute, out var uri) && uri.IsLoopback) settings.RedirectUri = redirect;
        return new ApiAuth { Kind = AuthKind.OAuth2, OAuth = settings };
    }

    /// <summary>An environment's <c>data</c>: nested objects flattened with dots, other values that are not text kept as JSON.</summary>
    public List<KeyValue> Variables(JsonNode? data, bool secret)
    {
        var variables = new List<KeyValue>();
        Flatten(data as JsonObject, "", variables, secret, 0);
        return variables;
    }

    private void Flatten(JsonObject? data, string prefix, List<KeyValue> variables, bool secret, int depth)
    {
        if (data is null || depth > 32) return;
        foreach (var (key, value) in data)
        {
            var name = prefix + key;
            if (value is JsonObject nested)
            {
                Flatten(nested, name + ".", variables, secret, depth + 1);
                continue;
            }
            var text = value is JsonValue scalar && scalar.TryGetValue<string>(out var plain) ? Template(plain) : value?.ToJsonString() ?? "";
            variables.Add(new KeyValue(name, text) { Secret = secret || PostmanScripts.LooksSecret(name) });
        }
    }

    /// <summary>Folders have no variables here: a folder's are added to the collection's where the name is not taken.</summary>
    public void FolderVariables(JsonNode? environment, ApiCollection collection)
    {
        var variables = Variables(environment, false);
        if (variables.Count == 0) return;
        _folderVariables++;
        foreach (var variable in variables.Where(variable => !collection.Variables.Any(other => other.Key == variable.Key))) collection.Variables.Add(variable);
    }

    public void Finish(ApiCollection collection)
    {
        _credentials.AddTo(collection, Warnings, "export");
        if (_unsupportedAuth.Count > 0) Warnings.Add("Sign-in that has no counterpart here: " + string.Join("; ", _unsupportedAuth.Take(5)) + (_unsupportedAuth.Count > 5 ? $" and {_unsupportedAuth.Count - 5} more" : "") + ".");
        if (_tags > 0) Warnings.Add($"{_tags} template tag{(_tags == 1 ? "" : "s")} ({{% … %}}) {(_tags == 1 ? "was" : "were")} left as text{(_taggedRequests.Count > 0 ? " in " + string.Join(", ", _taggedRequests.Take(3)) + (_taggedRequests.Count > 3 ? $" and {_taggedRequests.Count - 3} more" : "") : "")}: replace {(_tags == 1 ? "it" : "them")} with a value or a {{{{variable}}}}.");
        if (_folderVariables > 0) Warnings.Add($"The variables of {_folderVariables} folder{(_folderVariables == 1 ? "" : "s")} were added to the collection's variables, where the name was free.");
        if (Unsupported.Count > 0) Warnings.Add($"{Unsupported.Count} gRPC or WebSocket request{(Unsupported.Count == 1 ? " was" : "s were")} not imported: {string.Join(", ", Unsupported.Take(5))}{(Unsupported.Count > 5 ? " and more" : "")}.");
    }
}

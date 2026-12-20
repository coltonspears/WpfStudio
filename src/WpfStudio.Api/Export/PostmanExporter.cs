using System.Text.Json.Nodes;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>
/// A collection, or one folder of it, as a Postman v2.1 collection, so work can go back to Postman or to a colleague who
/// uses it. Credentials are left out as in every export; tests and captures become test scripts Postman runs.
/// </summary>
public static class PostmanExporter
{
    public const string Schema = "https://schema.getpostman.com/json/collection/v2.1.0/collection.json";

    public static string Export(ApiCollection collection, ApiFolder? folder = null)
    {
        var clean = ApiImporter.WithoutSecrets(collection);
        var source = folder is null ? null : Find(clean.Folders, folder.Id) ?? throw new ArgumentException("The folder is not in the collection.", nameof(folder));
        var document = new JsonObject
        {
            ["info"] = new JsonObject
            {
                ["_postman_id"] = Guid.NewGuid().ToString(),
                ["name"] = source is null ? clean.Name : clean.Name + " / " + source.Name,
                ["description"] = source?.Description ?? clean.Description,
                ["schema"] = Schema,
            },
            ["item"] = Items(source?.Folders ?? clean.Folders, source?.Requests ?? clean.Requests),
        };
        if (Auth(clean.Auth) is { } auth) document["auth"] = auth;
        var variables = new JsonArray();
        foreach (var variable in clean.Variables.Where(variable => variable.Key.Trim().Length > 0))
        {
            var entry = new JsonObject { ["key"] = variable.Key.Trim(), ["value"] = variable.Value };
            if (variable.Secret) entry["type"] = "secret";
            if (!variable.Enabled) entry["disabled"] = true;
            if (variable.Description.Length > 0) entry["description"] = variable.Description;
            variables.Add(entry);
        }
        if (variables.Count > 0) document["variable"] = variables;
        return document.ToJsonString(ApiJson.Readable);
    }

    private static ApiFolder? Find(List<ApiFolder> folders, string id)
    {
        foreach (var folder in folders)
        {
            if (folder.Id == id) return folder;
            if (Find(folder.Folders, id) is { } found) return found;
        }
        return null;
    }

    private static JsonArray Items(List<ApiFolder> folders, List<ApiRequest> requests)
    {
        var items = new JsonArray();
        foreach (var folder in folders)
        {
            var item = new JsonObject { ["name"] = folder.Name, ["item"] = Items(folder.Folders, folder.Requests) };
            if (folder.Description.Length > 0) item["description"] = folder.Description;
            items.Add(item);
        }
        foreach (var request in requests) items.Add(Item(request));
        return items;
    }

    private static JsonObject Item(ApiRequest request)
    {
        var node = new JsonObject
        {
            ["method"] = request.Method.Trim().Length > 0 ? request.Method.Trim().ToUpperInvariant() : "GET",
            ["header"] = Rows(request.Headers),
            ["url"] = Url(request),
        };
        if (request.Auth.Kind != AuthKind.Inherit && Auth(request.Auth) is { } auth) node["auth"] = auth;
        if (Body(request) is { } body) node["body"] = body;
        if (request.Description.Length > 0) node["description"] = request.Description;
        var item = new JsonObject { ["name"] = request.Name, ["request"] = node };
        var script = PostmanScripts.Write(request);
        if (script.Count > 0)
        {
            var exec = new JsonArray();
            foreach (var line in script) exec.Add(line);
            item["event"] = new JsonArray { new JsonObject { ["listen"] = "test", ["script"] = new JsonObject { ["type"] = "text/javascript", ["exec"] = exec } } };
        }
        if (!request.Settings.FollowRedirects || !request.Settings.VerifyCertificates)
        {
            var behavior = new JsonObject();
            if (!request.Settings.FollowRedirects) behavior["followRedirects"] = false;
            if (!request.Settings.VerifyCertificates) behavior["strictSSL"] = false;
            item["protocolProfileBehavior"] = behavior;
        }
        return item;
    }

    private static JsonObject Url(ApiRequest request)
    {
        var url = new JsonObject { ["raw"] = RequestUrl.Compose(request.Url, request.Query) };
        if (request.Query.Count > 0) url["query"] = Rows(request.Query);
        if (request.PathParameters.Count > 0)
        {
            // Postman names path parameters :id; {id} is written the same way so it is filled in there too.
            var raw = request.Url;
            foreach (var parameter in request.PathParameters) raw = raw.Replace("{" + parameter.Key + "}", ":" + parameter.Key, StringComparison.Ordinal);
            url["raw"] = RequestUrl.Compose(raw, request.Query);
            var variables = new JsonArray();
            foreach (var parameter in request.PathParameters) variables.Add(new JsonObject { ["key"] = parameter.Key, ["value"] = parameter.Value });
            url["variable"] = variables;
        }
        return url;
    }

    private static JsonArray Rows(IEnumerable<KeyValue> rows)
    {
        var array = new JsonArray();
        foreach (var row in rows.Where(row => row.Key.Length > 0 || row.Value.Length > 0))
        {
            var entry = new JsonObject { ["key"] = row.Key, ["value"] = row.Value };
            if (!row.Enabled) entry["disabled"] = true;
            if (row.Description.Length > 0) entry["description"] = row.Description;
            array.Add(entry);
        }
        return array;
    }

    private static JsonObject? Body(ApiRequest request)
    {
        JsonObject Raw(string language) => new() { ["mode"] = "raw", ["raw"] = request.Body, ["options"] = new JsonObject { ["raw"] = new JsonObject { ["language"] = language } } };
        switch (request.BodyMode)
        {
            case BodyMode.Json:
                return Raw("json");
            case BodyMode.Xml:
                return Raw("xml");
            case BodyMode.Text:
                return Raw("text");
            case BodyMode.GraphQL:
                return new JsonObject { ["mode"] = "graphql", ["graphql"] = new JsonObject { ["query"] = request.Body, ["variables"] = request.GraphQLVariables } };
            case BodyMode.FormUrlEncoded:
                return new JsonObject { ["mode"] = "urlencoded", ["urlencoded"] = Rows(request.Form) };
            case BodyMode.Multipart:
                var rows = new JsonArray();
                foreach (var row in request.Form.Where(row => row.Key.Length > 0))
                {
                    var entry = new JsonObject { ["key"] = row.Key, ["type"] = row.IsFile ? "file" : "text" };
                    if (row.IsFile) entry["src"] = row.Value; else entry["value"] = row.Value;
                    if (!row.Enabled) entry["disabled"] = true;
                    rows.Add(entry);
                }
                return new JsonObject { ["mode"] = "formdata", ["formdata"] = rows };
            case BodyMode.File:
                return new JsonObject { ["mode"] = "file", ["file"] = new JsonObject { ["src"] = request.BodyFilePath } };
            default:
                return null;
        }
    }

    private static JsonObject? Auth(ApiAuth auth)
    {
        static JsonArray Pairs(params (string Key, string Value)[] pairs)
        {
            var array = new JsonArray();
            foreach (var (key, value) in pairs) array.Add(new JsonObject { ["key"] = key, ["value"] = value, ["type"] = "string" });
            return array;
        }
        return auth.Kind switch
        {
            AuthKind.None => new JsonObject { ["type"] = "noauth" },
            AuthKind.Bearer => new JsonObject { ["type"] = "bearer", ["bearer"] = Pairs(("token", auth.Token)) },
            AuthKind.Basic => new JsonObject { ["type"] = "basic", ["basic"] = Pairs(("username", auth.UserName), ("password", auth.Password)) },
            AuthKind.ApiKey => new JsonObject { ["type"] = "apikey", ["apikey"] = Pairs(("key", auth.KeyName), ("value", auth.KeyValue), ("in", auth.KeyLocation == ApiKeyLocation.Query ? "query" : "header")) },
            AuthKind.OAuth2 when auth.OAuth is { } oauth => new JsonObject
            {
                ["type"] = "oauth2",
                ["oauth2"] = Pairs(
                    ("grant_type", oauth.Grant switch { OAuthGrant.Password => "password_credentials", OAuthGrant.AuthorizationCode => "authorization_code_with_pkce", _ => "client_credentials" }),
                    ("accessTokenUrl", oauth.TokenUrl), ("authUrl", oauth.AuthorizationUrl), ("clientId", oauth.ClientId), ("clientSecret", oauth.ClientSecret),
                    ("scope", oauth.Scopes), ("username", oauth.UserName), ("password", oauth.Password), ("redirect_uri", oauth.RedirectUri),
                    ("client_authentication", oauth.ClientAuthentication == OAuthClientAuthentication.Body ? "body" : "header"), ("addTokenTo", "header")),
            },
            _ => null,
        };
    }
}

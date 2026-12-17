using System.Text;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>
/// A request as it would go out, with variables, path and query parameters and sign-in filled in: what "Copy as"
/// turns into a curl command or a piece of code.
/// </summary>
public sealed class RequestSnapshot
{
    public string Method { get; private init; } = "GET";
    public required Uri Address { get; init; }
    /// <summary>The header rows typed into the request, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; private init; } = [];
    /// <summary>The header the sign-in adds: a bearer or OAuth 2.0 token, or an API key. Null for basic sign-in, which is in <see cref="Basic"/>.</summary>
    public KeyValuePair<string, string>? AuthHeader { get; private init; }
    public (string UserName, string Password)? Basic { get; private init; }
    /// <summary>The content type the body's kind implies, when no header row sets one.</summary>
    public string? ContentType { get; private init; }
    public BodyMode BodyMode { get; private init; }
    /// <summary>The body of a JSON, text or XML request, or the JSON envelope of a GraphQL one.</summary>
    public string Text { get; private init; } = "";
    /// <summary>The enabled form rows, resolved.</summary>
    public IReadOnlyList<KeyValue> Form { get; private init; } = [];
    public string FilePath { get; private init; } = "";
    public bool VerifyCertificates { get; private init; } = true;
    public bool FollowRedirects { get; private init; } = true;
    public int TimeoutSeconds { get; private init; }

    public bool HasBody => BodyMode != BodyMode.None && !(BodyMode == BodyMode.File && FilePath.Length == 0);
    public bool HasTextBody => BodyMode is BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL;

    /// <summary>True when credentials and secret variables were replaced by placeholders rather than written out.</summary>
    public bool SecretsLeftOut { get; private init; }

    /// <param name="includeSecrets">
    /// False writes <c>&lt;password&gt;</c>-style placeholders for the sign-in's credentials and leaves secret variables as
    /// their <c>{{name}}</c>, so what is copied can be pasted into a chat or a ticket. True writes them out.
    /// </param>
    public static RequestSnapshot Create(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, bool includeSecrets = true)
    {
        var variables = includeSecrets
            ? new VariableResolver(collection?.Variables, environment?.Variables)
            : new VariableResolver(collection?.Variables.Where(variable => !variable.Secret), environment?.Variables.Where(variable => !variable.Secret));
        string Credential(string value, string label) => includeSecrets ? variables.Resolve(value) : ApiImporter.IsReference(value) && value.Trim().Length > 0 ? value.Trim() : "<" + label + ">";
        if (GraphQLBody.SendsInAddress(request)) request = GraphQLBody.ForAddress(request, variables.Resolve);
        var auth = ApiRequestBuilder.EffectiveAuth(request, collection);
        // A key sent in the query string is part of the address: it is left out there too, as a placeholder that needs no encoding.
        var addressed = request;
        if (!includeSecrets && auth is { Kind: AuthKind.ApiKey, KeyLocation: ApiKeyLocation.Query })
        {
            addressed = ApiJson.Clone(request);
            addressed.Auth = new ApiAuth { Kind = AuthKind.ApiKey, KeyLocation = ApiKeyLocation.Query, KeyName = auth.KeyName, KeyValue = "API_KEY" };
        }
        var address = ApiRequestBuilder.ResolveAddress(addressed, collection, variables);
        var method = request.Method.Trim().ToUpperInvariant();
        var headers = request.Headers.Where(row => row.Enabled && row.Key.Trim().Length > 0)
            .Select(row => (Name: variables.Resolve(row.Key).Trim(), row.Value))
            .Select(row => new KeyValuePair<string, string>(row.Name, includeSecrets ? variables.Resolve(row.Value) : HeaderValue(row.Name, row.Value, variables))).ToList();
        bool Typed(string name) => headers.Exists(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
        KeyValuePair<string, string>? authHeader = null;
        (string, string)? basic = null;
        switch (auth.Kind)
        {
            case AuthKind.Bearer when !Typed("Authorization") && variables.Resolve(auth.Token).Trim() is { Length: > 0 }:
                authHeader = new("Authorization", "Bearer " + Credential(auth.Token, "token").Trim());
                break;
            case AuthKind.OAuth2 when !Typed("Authorization") && ApiRequestBuilder.AuthorizationFor(auth.OAuth?.Token) is { } authorization:
                authHeader = new("Authorization", includeSecrets ? authorization : authorization[..(authorization.IndexOf(' ', StringComparison.Ordinal) + 1)] + "<access token>");
                break;
            case AuthKind.Basic when !Typed("Authorization"):
                basic = (variables.Resolve(auth.UserName), Credential(auth.Password, "password"));
                break;
            case AuthKind.ApiKey when auth.KeyLocation == ApiKeyLocation.Header && variables.Resolve(auth.KeyName).Trim() is { Length: > 0 } keyName && !Typed(keyName):
                authHeader = new(keyName, Credential(auth.KeyValue, "api key"));
                break;
        }
        var contentType = request.BodyMode switch
        {
            BodyMode.Json or BodyMode.GraphQL => "application/json",
            BodyMode.Xml => "application/xml",
            BodyMode.Text => "text/plain",
            BodyMode.FormUrlEncoded => "application/x-www-form-urlencoded",
            _ => null,
        };
        return new RequestSnapshot
        {
            Method = method.Length == 0 ? "GET" : method,
            Address = address,
            Headers = headers,
            AuthHeader = authHeader,
            Basic = basic,
            ContentType = Typed("Content-Type") ? null : contentType,
            BodyMode = request.BodyMode,
            Text = request.BodyMode == BodyMode.GraphQL ? GraphQLBody.Compose(request.Body, request.GraphQLVariables, variables.Resolve, request.GraphQLOperation) : request.BodyMode is BodyMode.Json or BodyMode.Xml or BodyMode.Text ? variables.Resolve(request.Body) : "",
            Form = request.BodyMode is BodyMode.FormUrlEncoded or BodyMode.Multipart
                ? request.Form.Where(row => row.Enabled && row.Key.Length > 0).Select(row => new KeyValue(variables.Resolve(row.Key), row.IsFile ? variables.Resolve(row.Value).Trim('"') : variables.Resolve(row.Value)) { IsFile = row.IsFile && request.BodyMode == BodyMode.Multipart }).ToList()
                : [],
            FilePath = request.BodyMode == BodyMode.File ? variables.Resolve(request.BodyFilePath).Trim('"') : "",
            VerifyCertificates = request.Settings.VerifyCertificates,
            FollowRedirects = request.Settings.FollowRedirects,
            TimeoutSeconds = Math.Max(0, request.Settings.TimeoutSeconds),
            SecretsLeftOut = !includeSecrets,
        };
    }

    /// <summary>
    /// A typed header's value when secrets are left out. A header that carries a credential (Authorization, a cookie, or
    /// a name with key, token, secret, password or session in it) keeps a <c>{{variable}}</c> it refers to and its
    /// scheme, such as Bearer, but not a credential typed in.
    /// </summary>
    private static string HeaderValue(string name, string value, VariableResolver variables)
    {
        var authorization = name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase);
        if (!authorization && !PostmanScripts.LooksSecret(name) && !name.Contains("auth", StringComparison.OrdinalIgnoreCase)) return variables.Resolve(value);
        var trimmed = value.Trim();
        if (ApiImporter.IsReference(trimmed)) return trimmed;
        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        if (!authorization || space <= 0) return "<credential>";
        var credential = trimmed[(space + 1)..].Trim();
        return trimmed[..space] + " " + (credential.Length > 0 && ApiImporter.IsReference(credential) ? credential : "<credential>");
    }

    /// <summary>
    /// Every header to send, in order: the typed rows, the sign-in's, and the content type the body implies.
    /// </summary>
    /// <param name="basicAsHeader">Write basic sign-in as an Authorization header, for targets with no user and password option of their own.</param>
    /// <param name="withContentType">False for targets whose body sets its own content type.</param>
    public IReadOnlyList<KeyValuePair<string, string>> AllHeaders(bool basicAsHeader, bool withContentType)
    {
        var all = new List<KeyValuePair<string, string>>(Headers);
        if (AuthHeader is { } auth) all.Add(auth);
        if (basicAsHeader && Basic is { } basic) all.Add(new("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(basic.UserName + ":" + basic.Password))));
        if (withContentType && ContentType is { } contentType) all.Add(new("Content-Type", contentType));
        return all;
    }

    /// <summary>The typed Content-Type header's value, or the one the body implies.</summary>
    public string? EffectiveContentType => Headers.LastOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) is { Key: not null } typed ? typed.Value : ContentType;

    /// <summary>A URL-encoded form as it travels: <c>a=1&amp;b=x+y</c>.</summary>
    public string EncodedForm() => string.Join("&", Form.Select(row => Encode(row.Key) + "=" + Encode(row.Value)));

    private static string Encode(string value) => Uri.EscapeDataString(value).Replace("%20", "+", StringComparison.Ordinal);
}

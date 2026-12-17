using System.Text;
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

    public static RequestSnapshot Create(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment)
    {
        var variables = new VariableResolver(collection?.Variables, environment?.Variables);
        var address = ApiRequestBuilder.ResolveAddress(request, collection, variables);
        var method = request.Method.Trim().ToUpperInvariant();
        var headers = request.Headers.Where(row => row.Enabled && row.Key.Trim().Length > 0)
            .Select(row => new KeyValuePair<string, string>(variables.Resolve(row.Key).Trim(), variables.Resolve(row.Value))).ToList();
        bool Typed(string name) => headers.Exists(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
        var auth = ApiRequestBuilder.EffectiveAuth(request, collection);
        KeyValuePair<string, string>? authHeader = null;
        (string, string)? basic = null;
        switch (auth.Kind)
        {
            case AuthKind.Bearer when !Typed("Authorization") && variables.Resolve(auth.Token).Trim() is { Length: > 0 } token:
                authHeader = new("Authorization", "Bearer " + token);
                break;
            case AuthKind.OAuth2 when !Typed("Authorization") && ApiRequestBuilder.AuthorizationFor(auth.OAuth?.Token) is { } authorization:
                authHeader = new("Authorization", authorization);
                break;
            case AuthKind.Basic when !Typed("Authorization"):
                basic = (variables.Resolve(auth.UserName), variables.Resolve(auth.Password));
                break;
            case AuthKind.ApiKey when auth.KeyLocation == ApiKeyLocation.Header && variables.Resolve(auth.KeyName).Trim() is { Length: > 0 } keyName && !Typed(keyName):
                authHeader = new(keyName, variables.Resolve(auth.KeyValue));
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
            Text = request.BodyMode == BodyMode.GraphQL ? GraphQLBody.Compose(request.Body, request.GraphQLVariables, variables.Resolve) : request.BodyMode is BodyMode.Json or BodyMode.Xml or BodyMode.Text ? variables.Resolve(request.Body) : "",
            Form = request.BodyMode is BodyMode.FormUrlEncoded or BodyMode.Multipart
                ? request.Form.Where(row => row.Enabled && row.Key.Length > 0).Select(row => new KeyValue(variables.Resolve(row.Key), row.IsFile ? variables.Resolve(row.Value).Trim('"') : variables.Resolve(row.Value)) { IsFile = row.IsFile && request.BodyMode == BodyMode.Multipart }).ToList()
                : [],
            FilePath = request.BodyMode == BodyMode.File ? variables.Resolve(request.BodyFilePath).Trim('"') : "",
            VerifyCertificates = request.Settings.VerifyCertificates,
            FollowRedirects = request.Settings.FollowRedirects,
            TimeoutSeconds = Math.Max(0, request.Settings.TimeoutSeconds),
        };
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

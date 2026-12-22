using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>Whose sign-in a token is for: the settings, and the request and collection whose proxy, certificate checking and variables apply.</summary>
public sealed record OAuthContext(OAuthSettings Settings, ApiRequest? Request, ApiCollection? Collection, ApiEnvironment? Environment);

/// <summary>
/// Gets OAuth 2.0 tokens: client credentials, password, and authorization code with PKCE through the system browser
/// and a listener on 127.0.0.1, and renews them with refresh tokens. Token requests are sent by the
/// <see cref="ApiSender"/>, so they use the same proxy and certificate settings as the request they are for.
/// </summary>
public static class OAuthClient
{
    /// <summary>A token this close to expiring is renewed first, so it does not run out on the way to the server.</summary>
    public static readonly TimeSpan ExpirySkew = TimeSpan.FromSeconds(30);
    /// <summary>How long the browser sign-in may take before the listener gives up.</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    public static bool IsExpired(OAuthToken token, DateTimeOffset now) => token.ExpiresAt is { } expires && now >= expires - ExpirySkew;

    /// <summary>"Expires in 58 minutes", "Expired 3 minutes ago", or that the server did not say.</summary>
    public static string DescribeExpiry(OAuthToken? token, DateTimeOffset now)
    {
        if (token is null || token.AccessToken.Length == 0) return "No token yet.";
        if (token.ExpiresAt is not { } expires) return "The server did not say when the token expires.";
        var left = expires - now;
        var renewable = token.RefreshToken.Length > 0 ? " It is renewed when needed." : "";
        return left > TimeSpan.Zero ? $"Expires in {Span(left)} ({expires.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)}).{renewable}" : $"Expired {Span(-left)} ago.{renewable}";

        static string Span(TimeSpan span) => span.TotalHours >= 48 ? $"{(int)span.TotalDays} days" : span.TotalMinutes >= 120 ? $"{(int)span.TotalHours} hours" : span.TotalSeconds >= 120 ? $"{(int)span.TotalMinutes} minutes" : $"{Math.Max(0, (int)span.TotalSeconds)} seconds";
    }

    /// <summary>
    /// Before a request is sent with OAuth 2.0: makes sure its sign-in has a token that still works. An expired token is
    /// renewed with its refresh token; the client credentials and password grants get a new one without asking. The
    /// authorization code grant needs a person, so without a usable token the request is refused with what to do.
    /// True when a new token was stored in the sign-in's settings, for the caller to save.
    /// </summary>
    internal static async Task<bool> EnsureTokenAsync(ApiSender sender, ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, TimeProvider time, CancellationToken cancellationToken)
    {
        var auth = ApiRequestBuilder.EffectiveAuth(request, collection);
        if (auth.Kind != AuthKind.OAuth2) return false;
        // An Authorization header typed into the request is what gets sent, so no token is needed.
        if (request.Headers.Any(header => header.Enabled && header.Key.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase))) return false;
        var settings = auth.OAuth ??= new OAuthSettings();
        var token = settings.Token;
        if (token is { AccessToken.Length: > 0 } && !IsExpired(token, time.GetUtcNow())) return false;
        var context = new OAuthContext(settings, request, collection, environment);
        if (token is { RefreshToken.Length: > 0 })
        {
            try
            {
                settings.Token = await RefreshAsync(sender, context, time, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (ApiRequestException) when (settings.Grant != OAuthGrant.AuthorizationCode) { /* The refresh token ran out too: these grants can simply ask again. */ }
            catch (ApiRequestException exception)
            {
                throw new ApiRequestException("The OAuth 2.0 token expired and could not be renewed: " + exception.Message + " Under Auth, choose Get new token.", exception);
            }
        }
        if (settings.Grant == OAuthGrant.AuthorizationCode)
            throw new ApiRequestException(token is { AccessToken.Length: > 0 } ? "The OAuth 2.0 token has expired. Under Auth, choose Get new token to sign in again." : "This request signs in with OAuth 2.0 and has no token yet. Under Auth, choose Get new token.");
        settings.Token = await RequestTokenAsync(sender, context, null, time, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Gets a new token with the settings' grant. For the authorization code grant <paramref name="openBrowser"/> is
    /// given the address to sign in at, and the call waits for the browser to come back to this computer.
    /// </summary>
    public static async Task<OAuthToken> RequestTokenAsync(ApiSender sender, OAuthContext context, Action<Uri>? openBrowser, TimeProvider? time, CancellationToken cancellationToken, TimeSpan? signInTimeout = null)
    {
        time ??= TimeProvider.System;
        var variables = new VariableResolver(context.Collection?.Variables, context.Environment?.Variables, time);
        var settings = context.Settings;
        var form = new List<KeyValue>();
        switch (settings.Grant)
        {
            case OAuthGrant.ClientCredentials:
                form.Add(new("grant_type", "client_credentials"));
                break;
            case OAuthGrant.Password:
                form.Add(new("grant_type", "password"));
                form.Add(new("username", variables.Resolve(settings.UserName)));
                form.Add(new("password", variables.Resolve(settings.Password)));
                break;
            default:
                if (openBrowser is null) throw new ApiRequestException("The authorization code grant signs in in the browser. Under Auth, choose Get new token.");
                Require(variables.Resolve(settings.ClientId), "client id");
                Require(variables.Resolve(settings.TokenUrl), "token URL");
                var (code, redirect, verifier) = await AuthorizeAsync(settings, variables, openBrowser, signInTimeout ?? SignInTimeout, cancellationToken).ConfigureAwait(false);
                form.Add(new("grant_type", "authorization_code"));
                form.Add(new("code", code));
                form.Add(new("redirect_uri", redirect));
                form.Add(new("code_verifier", verifier));
                break;
        }
        if (settings.Grant != OAuthGrant.AuthorizationCode)
        {
            if (variables.Resolve(settings.Scopes).Trim() is { Length: > 0 } scopes) form.Add(new("scope", scopes));
            if (variables.Resolve(settings.Audience).Trim() is { Length: > 0 } audience) form.Add(new("audience", audience));
        }
        return await SendTokenRequestAsync(sender, context, variables, form, null, time, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Exchanges the settings' refresh token for a new access token. The refresh token is kept when the server sends no new one.</summary>
    public static Task<OAuthToken> RefreshAsync(ApiSender sender, OAuthContext context, TimeProvider? time, CancellationToken cancellationToken)
    {
        time ??= TimeProvider.System;
        var previous = context.Settings.Token;
        if (previous is null || previous.RefreshToken.Length == 0) throw new ApiRequestException("There is no refresh token to renew the token with. Under Auth, choose Get new token.");
        var variables = new VariableResolver(context.Collection?.Variables, context.Environment?.Variables, time);
        List<KeyValue> form = [new("grant_type", "refresh_token"), new("refresh_token", previous.RefreshToken)];
        return SendTokenRequestAsync(sender, context, variables, form, previous, time, cancellationToken);
    }

    private static async Task<OAuthToken> SendTokenRequestAsync(ApiSender sender, OAuthContext context, VariableResolver variables, List<KeyValue> form, OAuthToken? previous, TimeProvider time, CancellationToken cancellationToken)
    {
        var settings = context.Settings;
        var tokenUrl = Require(variables.Resolve(settings.TokenUrl), "token URL");
        var clientId = Require(variables.Resolve(settings.ClientId), "client id");
        var secret = variables.Resolve(settings.ClientSecret);
        var auth = new ApiAuth { Kind = AuthKind.None };
        // RFC 6749 2.3.1: the id and secret are form-encoded before they go into the Basic header. A public client has no secret and names itself in the body.
        if (settings.ClientAuthentication == OAuthClientAuthentication.BasicHeader && secret.Length > 0)
            auth = new ApiAuth { Kind = AuthKind.Basic, UserName = FormEncode(clientId), Password = FormEncode(secret) };
        else
        {
            form.Add(new("client_id", clientId));
            if (secret.Length > 0) form.Add(new("client_secret", secret));
        }
        var request = new ApiRequest
        {
            Name = "OAuth 2.0 token", Method = "POST", Url = tokenUrl, BodyMode = BodyMode.FormUrlEncoded, Form = form, Auth = auth,
            Headers = [new("Accept", "application/json")],
            Proxy = context.Request?.Proxy ?? new ProxyOverride(),
            Settings = new RequestSettings { TimeoutSeconds = context.Request?.Settings.TimeoutSeconds is > 0 and var seconds ? seconds : 100, FollowRedirects = false, VerifyCertificates = context.Request?.Settings.VerifyCertificates ?? true, UseCookies = false },
        };
        // Everything above is already resolved; the collection is passed on for its proxy alone, so nothing is resolved twice.
        var proxyOnly = context.Collection is null ? null : new ApiCollection { Name = context.Collection.Name, Proxy = context.Collection.Proxy };
        ApiResponse response;
        try
        {
            response = await sender.SendAsync(request, proxyOnly, null, cancellationToken).ConfigureAwait(false);
        }
        catch (ApiRequestException exception)
        {
            throw new ApiRequestException("The token could not be requested: " + exception.Message, exception);
        }
        return ReadToken(response, previous, time.GetUtcNow());
    }

    internal static OAuthToken ReadToken(ApiResponse response, OAuthToken? previous, DateTimeOffset now)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var document = JsonDocument.Parse(response.Text);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                // "refresh_token": null means there is none, not the text "null".
                foreach (var property in document.RootElement.EnumerateObject().Where(property => property.Value.ValueKind != JsonValueKind.Null))
                    values[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.GetRawText();
        }
        catch (JsonException)
        {
            // Some servers answer as a form unless asked firmly for JSON.
            foreach (var (key, value) in ParseQuery(response.Text.Trim())) values[key] = value;
        }
        if (values.TryGetValue("error", out var error) || !response.IsSuccess)
        {
            var description = values.GetValueOrDefault("error_description") ?? values.GetValueOrDefault("message") ?? "";
            throw new ApiRequestException($"The authorization server refused the token request ({response.StatusCode} {response.ReasonPhrase})"
                + (error is { Length: > 0 } ? ": " + error : "") + (description.Length > 0 ? ": " + description : "") + ". Check the token URL, client id, secret and scopes under Auth.");
        }
        if (!values.TryGetValue("access_token", out var access) || access.Length == 0)
            throw new ApiRequestException("The authorization server's answer holds no access_token. Check that the token URL is the token endpoint.");
        var token = new OAuthToken
        {
            AccessToken = access,
            TokenType = values.GetValueOrDefault("token_type") is { Length: > 0 } type ? type : "Bearer",
            RefreshToken = values.GetValueOrDefault("refresh_token") is { Length: > 0 } refresh ? refresh : previous?.RefreshToken ?? "",
            Scope = values.GetValueOrDefault("scope") ?? previous?.Scope ?? "",
            ObtainedAt = now,
        };
        if (values.TryGetValue("expires_in", out var expires) && double.TryParse(expires, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0 && seconds < 10L * 365 * 24 * 3600)
            token.ExpiresAt = now.AddSeconds(seconds);
        return token;
    }

    // ------------------------------------------------------------------ authorization code with PKCE

    private static async Task<(string Code, string RedirectUri, string Verifier)> AuthorizeAsync(OAuthSettings settings, VariableResolver variables, Action<Uri> openBrowser, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var authorizationUrl = Require(variables.Resolve(settings.AuthorizationUrl), "authorization URL");
        if (!Uri.TryCreate(authorizationUrl, UriKind.Absolute, out var page) || page.Scheme is not ("https" or "http"))
            throw new ApiRequestException($"'{authorizationUrl}' is not an http or https address. Enter the authorization server's sign-in address under Auth.");
        using var listener = new OAuthLoopbackListener(variables.Resolve(settings.RedirectUri));
        var state = Random(16);
        var verifier = Random(32);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = new StringBuilder();
        void Add(string name, string value) => query.Append(query.Length == 0 ? "" : "&").Append(name).Append('=').Append(Uri.EscapeDataString(value));
        Add("response_type", "code");
        Add("client_id", variables.Resolve(settings.ClientId).Trim());
        Add("redirect_uri", listener.RedirectUri);
        if (variables.Resolve(settings.Scopes).Trim() is { Length: > 0 } scopes) Add("scope", scopes);
        if (variables.Resolve(settings.Audience).Trim() is { Length: > 0 } audience) Add("audience", audience);
        Add("state", state);
        Add("code_challenge", challenge);
        Add("code_challenge_method", "S256");
        var address = new UriBuilder(page) { Query = page.Query.Length > 1 ? page.Query[1..] + "&" + query : query.ToString() }.Uri;
        // The listener is already bound, so the browser cannot come back before something is there to hear it.
        using var abandon = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waiting = listener.WaitAsync(state, timeout, abandon.Token);
        try
        {
            openBrowser(address);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or IOException)
        {
            // Stops the wait at once rather than after the sign-in timeout.
            await abandon.CancelAsync().ConfigureAwait(false);
            await ObserveAsync(waiting).ConfigureAwait(false);
            throw new ApiRequestException("The browser could not be opened for the sign-in: " + exception.Message, exception);
        }
        var answer = await waiting.ConfigureAwait(false);
        if (answer.TryGetValue("error", out var error))
            throw new ApiRequestException("The sign-in was refused: " + error + (answer.TryGetValue("error_description", out var description) && description.Length > 0 ? ": " + description : "") + ".");
        if (!answer.TryGetValue("code", out var code) || code.Length == 0) throw new ApiRequestException("The browser came back without an authorization code. Check the authorization URL under Auth.");
        return (code, listener.RedirectUri, verifier);
    }

    private static async Task ObserveAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ApiRequestException or OperationCanceledException or ObjectDisposedException) { }
    }

    private static string Require(string value, string what) =>
        value.Trim().Length > 0 ? value.Trim() : throw new ApiRequestException($"OAuth 2.0 needs a {what}. Enter it under Auth.");

    private static string Random(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string FormEncode(string value) => Uri.EscapeDataString(value).Replace("%20", "+", StringComparison.Ordinal);

    internal static IEnumerable<KeyValuePair<string, string>> ParseQuery(string query)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var (name, value) = equals < 0 ? (pair, "") : (pair[..equals], pair[(equals + 1)..]);
            yield return new(Decode(name), Decode(value));
        }
        static string Decode(string text)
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
    }
}

namespace WpfStudio.Api.Models;

/// <summary>How an OAuth 2.0 token is asked for.</summary>
public enum OAuthGrant
{
    /// <summary>The application signs in as itself with its client id and secret.</summary>
    ClientCredentials,
    /// <summary>A user name and password are exchanged for a token. Only for servers that still allow it.</summary>
    Password,
    /// <summary>The user signs in in the browser; the code that comes back is exchanged for a token, with PKCE.</summary>
    AuthorizationCode,
}

/// <summary>Where the client id and secret go in a token request.</summary>
public enum OAuthClientAuthentication { BasicHeader, Body }

/// <summary>What an OAuth 2.0 sign-in needs, and the token it last produced.</summary>
public sealed class OAuthSettings
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public OAuthGrant Grant { get; set; } = OAuthGrant.ClientCredentials;
    public string TokenUrl { get; set; } = "";
    /// <summary>The page the browser opens for the authorization code grant.</summary>
    public string AuthorizationUrl { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>Empty for a public client, which proves itself with PKCE alone.</summary>
    public string ClientSecret { get; set; } = "";
    /// <summary>Scopes separated by spaces.</summary>
    public string Scopes { get; set; } = "";
    /// <summary>The API the token is for, where the server asks for one (Auth0, for example).</summary>
    public string Audience { get; set; } = "";
    public OAuthClientAuthentication ClientAuthentication { get; set; } = OAuthClientAuthentication.BasicHeader;
    /// <summary>For the password grant.</summary>
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>
    /// Where the browser is sent back to after signing in: an http address on 127.0.0.1 or localhost, as registered with
    /// the authorization server. Without a port, a free one is chosen each time.
    /// </summary>
    public string RedirectUri { get; set; } = OAuthDefaults.RedirectUri;
    /// <summary>The token in use. Kept with the request or collection so the next send does not sign in again.</summary>
    public OAuthToken? Token { get; set; }
}

public static class OAuthDefaults
{
    public const string RedirectUri = "http://127.0.0.1/callback";
    /// <summary>The redirect addresses authorization servers commonly have registered for desktop applications.</summary>
    public static IReadOnlyList<string> RedirectUris { get; } = [RedirectUri, "http://localhost/callback", "http://localhost"];
}

/// <summary>An access token, what renews it, and when it stops working.</summary>
public sealed class OAuthToken
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public string AccessToken { get; set; } = "";
    /// <summary>The word sent before the token in the Authorization header; Bearer almost always.</summary>
    public string TokenType { get; set; } = "Bearer";
    public string RefreshToken { get; set; } = "";
    /// <summary>Null when the server did not say; the token is then used until a request is refused.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    public string Scope { get; set; } = "";
    public DateTimeOffset ObtainedAt { get; set; }
}

using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// What the boxes of the sign-in editors offer.
/// </summary>
internal static class AuthChoices
{
    private static readonly Choice<AuthKind> Inherit =
        new(AuthKind.Inherit, "Inherit from collection", "Uses the collection's sign-in.");

    private static readonly Choice<AuthKind>[] CollectionKinds =
    [
        new(AuthKind.None, "No auth", "Sends no credentials."),
        new(AuthKind.Bearer, "Bearer token", "Sends Authorization: Bearer and the token. Use {{variables}} to keep tokens out of requests."),
        new(AuthKind.Basic, "Basic auth", "Sends the user name and password, base64-encoded, in Authorization."),
        new(AuthKind.ApiKey, "API key", "Sends a key in a header or the query string."),
        new(AuthKind.OAuth2, "OAuth 2.0", "Gets a token from the authorization server, sends it as a bearer token, and renews it when it expires."),
    ];

    public static IReadOnlyList<Choice<ApiKeyLocation>> KeyLocations { get; } =
    [
        new(ApiKeyLocation.Header, "Header"),
        new(ApiKeyLocation.Query, "Query parameter"),
    ];

    public static IReadOnlyList<Choice<OAuthGrant>> Grants { get; } =
    [
        new(OAuthGrant.AuthorizationCode, "Authorization code (with PKCE)", "You sign in in the browser; WpfStudio listens on 127.0.0.1 for the answer, once, for up to five minutes."),
        new(OAuthGrant.ClientCredentials, "Client credentials", "The application signs in as itself with its client id and secret. No user is involved."),
        new(OAuthGrant.Password, "Password", "A user name and password are exchanged for a token. Only for servers that still allow it."),
    ];

    public static IReadOnlyList<Choice<OAuthClientAuthentication>> ClientAuthentications { get; } =
    [
        new(OAuthClientAuthentication.BasicHeader, "Send as Basic auth header"),
        new(OAuthClientAuthentication.Body, "Send in the request body"),
    ];

    public static IReadOnlyList<Choice<AuthKind>> KindsFor(EditorTarget target) =>
        target == EditorTarget.Request ? [Inherit, .. CollectionKinds] : CollectionKinds;
}

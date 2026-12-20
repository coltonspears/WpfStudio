using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Asks the authorization server for a token with the settings shown, for the auth editor's "Get new token". Null when
/// nothing was obtained; the owner has then said why.
/// </summary>
public delegate Task<OAuthToken?> OAuthTokenRequester(OAuthSettings settings, CancellationToken cancellationToken);

/// <summary>How a request or collection signs in.</summary>
public sealed partial class AuthEditorViewModel : ObservableObject
{
    private static readonly Choice<AuthKind>[] Common =
    [
        new(AuthKind.None, "No auth", "Sends no credentials."),
        new(AuthKind.Bearer, "Bearer token", "Sends Authorization: Bearer and the token. Use {{variables}} to keep tokens out of requests."),
        new(AuthKind.Basic, "Basic auth", "Sends the user name and password, base64-encoded, in Authorization."),
        new(AuthKind.ApiKey, "API key", "Sends a key in a header or the query string."),
        new(AuthKind.OAuth2, "OAuth 2.0", "Gets a token from the authorization server, sends it as a bearer token, and renews it when it expires."),
    ];

    private readonly IMessenger _messenger;
    private OAuthTokenRequester? _requestToken;
    private bool _quiet;

    public AuthEditorViewModel(
        bool allowInherit,
        OAuthTokenRequester? requestToken = null,
        IMessenger? messenger = null)
    {
        _requestToken = requestToken;
        _messenger = messenger ?? new WeakReferenceMessenger();
        CanRequestToken = requestToken is not null;
        Kinds = allowInherit
            ? [new(AuthKind.Inherit, "Inherit from collection", "Uses the collection's sign-in."), .. Common]
            : Common;
    }

    public IReadOnlyList<Choice<AuthKind>> Kinds { get; }

    public IReadOnlyList<Choice<ApiKeyLocation>> KeyLocations { get; } =
    [
        new(ApiKeyLocation.Header, "Header"),
        new(ApiKeyLocation.Query, "Query parameter"),
    ];

    public IReadOnlyList<Choice<OAuthGrant>> Grants { get; } =
    [
        new(OAuthGrant.AuthorizationCode, "Authorization code (with PKCE)", "You sign in in the browser; WpfStudio listens on 127.0.0.1 for the answer, once, for up to five minutes."),
        new(OAuthGrant.ClientCredentials, "Client credentials", "The application signs in as itself with its client id and secret. No user is involved."),
        new(OAuthGrant.Password, "Password", "A user name and password are exchanged for a token. Only for servers that still allow it."),
    ];

    public IReadOnlyList<Choice<OAuthClientAuthentication>> ClientAuthentications { get; } =
    [
        new(OAuthClientAuthentication.BasicHeader, "Send as Basic auth header"),
        new(OAuthClientAuthentication.Body, "Send in the request body"),
    ];

    public IReadOnlyList<string> RedirectUris => OAuthDefaults.RedirectUris;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Explanation))]
    public partial AuthKind Kind { get; set; } = AuthKind.None;

    [ObservableProperty]
    public partial string Token { get; set; } = "";

    [ObservableProperty]
    public partial string UserName { get; set; } = "";

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial string KeyName { get; set; } = "X-API-Key";

    [ObservableProperty]
    public partial string KeyValue { get; set; } = "";

    [ObservableProperty]
    public partial ApiKeyLocation KeyLocation { get; set; } = ApiKeyLocation.Header;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GrantExplanation))]
    [NotifyPropertyChangedFor(nameof(IsAuthorizationCode))]
    [NotifyPropertyChangedFor(nameof(IsPasswordGrant))]
    public partial OAuthGrant Grant { get; set; } = OAuthGrant.AuthorizationCode;

    [ObservableProperty]
    public partial string TokenUrl { get; set; } = "";

    [ObservableProperty]
    public partial string AuthorizationUrl { get; set; } = "";

    [ObservableProperty]
    public partial string ClientId { get; set; } = "";

    [ObservableProperty]
    public partial string ClientSecret { get; set; } = "";

    [ObservableProperty]
    public partial string Scopes { get; set; } = "";

    [ObservableProperty]
    public partial string Audience { get; set; } = "";

    [ObservableProperty]
    public partial OAuthClientAuthentication ClientAuthentication { get; set; } = OAuthClientAuthentication.BasicHeader;

    [ObservableProperty]
    public partial string OAuthUserName { get; set; } = "";

    [ObservableProperty]
    public partial string OAuthPassword { get; set; } = "";

    [ObservableProperty]
    public partial string RedirectUri { get; set; } = OAuthDefaults.RedirectUri;

    /// <summary>The token in use: kept with the request or collection, protected on disk like the other credentials.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToken))]
    [NotifyPropertyChangedFor(nameof(TokenStatus))]
    [NotifyCanExecuteChangedFor(nameof(ClearTokenCommand))]
    public partial OAuthToken? CurrentToken { get; set; }

    [ObservableProperty]
    public partial bool CanRequestToken { get; private set; }

    public string Explanation => Kinds.FirstOrDefault(choice => choice.Value == Kind)?.Description ?? "";

    public string GrantExplanation => Grants.FirstOrDefault(choice => choice.Value == Grant)?.Description ?? "";

    public bool IsAuthorizationCode => Grant == OAuthGrant.AuthorizationCode;

    public bool IsPasswordGrant => Grant == OAuthGrant.Password;

    public bool HasToken => CurrentToken is { AccessToken.Length: > 0 };

    /// <summary>"No token yet", "Expires in 42 minutes", "Expired; renewed on the next send".</summary>
    public string TokenStatus => OAuthClient.DescribeExpiry(CurrentToken, DateTimeOffset.Now);

    /// <summary>Lets an editor made before its owner was known get tokens.</summary>
    internal void Connect(OAuthTokenRequester requestToken)
    {
        _requestToken = requestToken;
        CanRequestToken = true;
    }

    public void Load(ApiAuth auth)
    {
        Kind = auth.Kind;
        Token = auth.Token;
        UserName = auth.UserName;
        Password = auth.Password;
        KeyName = auth.KeyName;
        KeyValue = auth.KeyValue;
        KeyLocation = auth.KeyLocation;
        var oauth = auth.OAuth ?? new OAuthSettings { Grant = OAuthGrant.AuthorizationCode };
        Grant = oauth.Grant;
        TokenUrl = oauth.TokenUrl;
        AuthorizationUrl = oauth.AuthorizationUrl;
        ClientId = oauth.ClientId;
        ClientSecret = oauth.ClientSecret;
        Scopes = oauth.Scopes;
        Audience = oauth.Audience;
        ClientAuthentication = oauth.ClientAuthentication;
        OAuthUserName = oauth.UserName;
        OAuthPassword = oauth.Password;
        RedirectUri = oauth.RedirectUri;
        CurrentToken = oauth.Token;
    }

    public ApiAuth ToModel() => new()
    {
        Kind = Kind,
        Token = Token,
        UserName = UserName,
        Password = Password,
        KeyName = KeyName,
        KeyValue = KeyValue,
        KeyLocation = KeyLocation,
        // OAuth settings are kept while another kind is chosen, so switching back does not lose them.
        OAuth = Kind == AuthKind.OAuth2 || HasOAuthSettings ? ToOAuth() : null,
    };

    private bool HasOAuthSettings => TokenUrl.Length > 0
        || AuthorizationUrl.Length > 0
        || ClientId.Length > 0
        || CurrentToken is not null;

    private OAuthSettings ToOAuth() => new()
    {
        Grant = Grant,
        TokenUrl = TokenUrl.Trim(),
        AuthorizationUrl = AuthorizationUrl.Trim(),
        ClientId = ClientId.Trim(),
        ClientSecret = ClientSecret,
        Scopes = Scopes.Trim(),
        Audience = Audience.Trim(),
        ClientAuthentication = ClientAuthentication,
        UserName = OAuthUserName,
        Password = OAuthPassword,
        RedirectUri = RedirectUri.Trim().Length > 0 ? RedirectUri.Trim() : OAuthDefaults.RedirectUri,
        Token = CurrentToken is null ? null : ApiJson.Clone(CurrentToken),
    };

    /// <summary>A token renewed while sending: shown here without marking the request as edited.</summary>
    internal void TokenRenewed(OAuthToken? token)
    {
        _quiet = true;
        try
        {
            CurrentToken = token;
        }
        finally
        {
            _quiet = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_requestToken is null)
        {
            return;
        }

        if (await _requestToken(ToOAuth(), cancellationToken) is { } token)
        {
            CurrentToken = token;
        }
    }

    [RelayCommand(CanExecute = nameof(HasToken))]
    private void ClearToken()
    {
        CurrentToken = null;
    }

    /// <summary>Re-reads the expiry, which moves with the clock.</summary>
    internal void RefreshStatus()
    {
        OnPropertyChanged(nameof(TokenStatus));
    }

    partial void OnKindChanged(AuthKind value)
    {
        NotifyChanged();
    }

    partial void OnTokenChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnUserNameChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnPasswordChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnKeyNameChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnKeyValueChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnKeyLocationChanged(ApiKeyLocation value)
    {
        NotifyChanged();
    }

    partial void OnGrantChanged(OAuthGrant value)
    {
        NotifyChanged();
    }

    partial void OnTokenUrlChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnAuthorizationUrlChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnClientIdChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnClientSecretChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnScopesChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnAudienceChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnClientAuthenticationChanged(OAuthClientAuthentication value)
    {
        NotifyChanged();
    }

    partial void OnOAuthUserNameChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnOAuthPasswordChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnRedirectUriChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnCurrentTokenChanged(OAuthToken? value)
    {
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        if (_quiet)
        {
            return;
        }

        _messenger.Send(new AuthChangedMessage(this));
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The OAuth 2.0 settings of a sign-in, and the token got with them. Every observable property is an edit, sent as a
/// <see cref="RequestEditedMessage"/>, except a token that was renewed while sending.
/// </summary>
[NotifyPropertyChangedRecipients]
public sealed partial class OAuthEditorViewModel(IMessenger messenger, OAuthTokenRequester? requestToken) : ObservableRecipient(messenger)
{
    private bool _isRenewing;

    /// <summary>
    /// The ways to get a token.
    /// </summary>
    public IReadOnlyList<Choice<OAuthGrant>> Grants => AuthChoices.Grants;

    /// <summary>
    /// The ways the application can prove itself to the authorization server.
    /// </summary>
    public IReadOnlyList<Choice<OAuthClientAuthentication>> ClientAuthentications => AuthChoices.ClientAuthentications;

    /// <summary>
    /// The redirect addresses suggested. Another one can be typed.
    /// </summary>
    public IReadOnlyList<string> RedirectUris => OAuthDefaults.RedirectUris;

    /// <summary>
    /// How a token is got, which decides which of the other settings are needed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GrantExplanation))]
    [NotifyPropertyChangedFor(nameof(IsAuthorizationCode))]
    [NotifyPropertyChangedFor(nameof(IsPasswordGrant))]
    public partial OAuthGrant Grant { get; set; } = OAuthGrant.AuthorizationCode;

    /// <summary>
    /// Where a token is asked for and renewed.
    /// </summary>
    [ObservableProperty]
    public partial string TokenUrl { get; set; } = "";

    /// <summary>
    /// The page the browser opens to sign in.
    /// </summary>
    [ObservableProperty]
    public partial string AuthorizationUrl { get; set; } = "";

    /// <summary>
    /// The application's id at the authorization server.
    /// </summary>
    [ObservableProperty]
    public partial string ClientId { get; set; } = "";

    /// <summary>
    /// The application's secret. Empty for a public client.
    /// </summary>
    [ObservableProperty]
    public partial string ClientSecret { get; set; } = "";

    /// <summary>
    /// What the token may be used for, separated by spaces.
    /// </summary>
    [ObservableProperty]
    public partial string Scopes { get; set; } = "";

    /// <summary>
    /// The API the token is for, where the server asks for one.
    /// </summary>
    [ObservableProperty]
    public partial string Audience { get; set; } = "";

    /// <summary>
    /// How the client id and secret are sent.
    /// </summary>
    [ObservableProperty]
    public partial OAuthClientAuthentication ClientAuthentication { get; set; } = OAuthClientAuthentication.BasicHeader;

    /// <summary>
    /// The user name for the password grant.
    /// </summary>
    [ObservableProperty]
    public partial string UserName { get; set; } = "";

    /// <summary>
    /// The password for the password grant.
    /// </summary>
    [ObservableProperty]
    public partial string Password { get; set; } = "";

    /// <summary>
    /// Where the browser returns to after signing in, as registered with the server.
    /// </summary>
    [ObservableProperty]
    public partial string RedirectUri { get; set; } = OAuthDefaults.RedirectUri;

    /// <summary>
    /// The token in use: kept with the request or collection, protected on disk like the other credentials.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToken))]
    [NotifyPropertyChangedFor(nameof(TokenStatus))]
    [NotifyCanExecuteChangedFor(nameof(ClearTokenCommand))]
    public partial OAuthToken? CurrentToken { get; set; }

    /// <summary>
    /// How the chosen grant works, in a sentence.
    /// </summary>
    public string GrantExplanation => Grants.FirstOrDefault(choice => choice.Value == Grant)?.Description ?? "";

    /// <summary>
    /// The grant signs in in the browser, so it needs an authorization address and a redirect address.
    /// </summary>
    public bool IsAuthorizationCode => Grant == OAuthGrant.AuthorizationCode;

    /// <summary>
    /// The grant exchanges a user name and password, so it needs both.
    /// </summary>
    public bool IsPasswordGrant => Grant == OAuthGrant.Password;

    /// <summary>
    /// There is a token to send or to forget.
    /// </summary>
    public bool HasToken => CurrentToken is { AccessToken.Length: > 0 };

    /// <summary>
    /// Something was set up, so the settings are saved whichever kind of sign-in is chosen.
    /// </summary>
    public bool HasSettings =>
        TokenUrl.Length > 0
        || AuthorizationUrl.Length > 0
        || ClientId.Length > 0
        || CurrentToken is not null;

    /// <summary>
    /// "No token yet", "Expires in 42 minutes", "Expired; renewed on the next send".
    /// </summary>
    public string TokenStatus => OAuthClient.DescribeExpiry(CurrentToken, DateTimeOffset.Now);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanGetToken))]
    private async Task GetTokenAsync(CancellationToken cancellationToken)
    {
        if (requestToken is not null && await requestToken(ToModel(), cancellationToken) is { } token)
        {
            CurrentToken = token;
        }
    }

    [RelayCommand(CanExecute = nameof(HasToken))]
    private void ClearToken() => CurrentToken = null;

    /// <summary>
    /// Shows saved settings, or the defaults when there are none.
    /// </summary>
    public void Load(OAuthSettings? settings)
    {
        var shown = settings ?? new OAuthSettings { Grant = OAuthGrant.AuthorizationCode };

        Grant = shown.Grant;
        TokenUrl = shown.TokenUrl;
        AuthorizationUrl = shown.AuthorizationUrl;
        ClientId = shown.ClientId;
        ClientSecret = shown.ClientSecret;
        Scopes = shown.Scopes;
        Audience = shown.Audience;
        ClientAuthentication = shown.ClientAuthentication;
        UserName = shown.UserName;
        Password = shown.Password;
        RedirectUri = shown.RedirectUri;
        CurrentToken = shown.Token;
    }

    /// <summary>
    /// The settings as they are saved and sent, with a copy of the token.
    /// </summary>
    public OAuthSettings ToModel() => new()
    {
        Grant = Grant,
        TokenUrl = TokenUrl.Trim(),
        AuthorizationUrl = AuthorizationUrl.Trim(),
        ClientId = ClientId.Trim(),
        ClientSecret = ClientSecret,
        Scopes = Scopes.Trim(),
        Audience = Audience.Trim(),
        ClientAuthentication = ClientAuthentication,
        UserName = UserName,
        Password = Password,
        RedirectUri = RedirectUri.Trim().Length > 0 ? RedirectUri.Trim() : OAuthDefaults.RedirectUri,
        Token = CurrentToken is null ? null : ApiJson.Clone(CurrentToken),
    };

    /// <summary>
    /// Shows a token renewed while sending, without marking the request as edited.
    /// </summary>
    internal void TokenRenewed(OAuthToken? token)
    {
        _isRenewing = true;
        try
        {
            CurrentToken = token;
        }
        finally
        {
            _isRenewing = false;
        }
    }

    /// <summary>
    /// Reads the expiry again, which moves with the clock.
    /// </summary>
    internal void RefreshStatus() => OnPropertyChanged(nameof(TokenStatus));

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        if (!_isRenewing)
        {
            Messenger.Send<RequestEditedMessage>();
        }
    }

    private bool CanGetToken() => requestToken is not null;
}

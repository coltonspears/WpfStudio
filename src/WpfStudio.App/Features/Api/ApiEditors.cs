using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.App.Features.Api;

/// <summary>An entry of a combo box: the value it stands for, what it is called, and a line about it.</summary>
public sealed record Choice<T>(T Value, string Label, string Description = "");

/// <summary>One editable row of a parameter, header, form or variable table.</summary>
public sealed partial class KeyValueRowViewModel : ObservableObject
{
    [ObservableProperty] public partial bool Enabled { get; set; } = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ValueSuggestions))] public partial string Key { get; set; } = "";
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial bool Secret { get; set; }
    [ObservableProperty] public partial bool IsFile { get; set; }

    public event Action<KeyValueRowViewModel>? Changed;
    public bool IsBlank => Key.Length == 0 && Value.Length == 0 && Description.Length == 0;
    /// <summary>For a header row: the usual values of the header named, offered as its value is typed.</summary>
    public IReadOnlyList<string> ValueSuggestions => HeaderCatalog.ValuesFor(Key);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(ValueSuggestions)) Changed?.Invoke(this);
    }

    public static KeyValueRowViewModel From(KeyValue model) => new()
    {
        Enabled = model.Enabled, Key = model.Key, Value = model.Value, Description = model.Description, Secret = model.Secret, IsFile = model.IsFile,
    };

    public KeyValue ToModel() => new() { Enabled = Enabled, Key = Key, Value = Value, Description = Description, Secret = Secret, IsFile = IsFile };
}

/// <summary>
/// A table of rows that always ends with a blank one, as in Postman: typing into it adds the row and a new blank one
/// below. <see cref="Changed"/> fires for every edit, so the request and the address bar stay in step.
/// </summary>
public sealed partial class KeyValueTableViewModel : ObservableObject
{
    private readonly Func<Task<string?>>? _pickFile;
    private bool _loading;

    public KeyValueTableViewModel(string keyPlaceholder = "Key", string valuePlaceholder = "Value", bool allowFiles = false, bool allowSecrets = false, Func<Task<string?>>? pickFile = null)
    {
        KeyPlaceholder = keyPlaceholder; ValuePlaceholder = valuePlaceholder; AllowFiles = allowFiles; AllowSecrets = allowSecrets; _pickFile = pickFile;
        AddBlank();
    }

    public ObservableCollection<KeyValueRowViewModel> Rows { get; } = [];
    public string KeyPlaceholder { get; }
    public string ValuePlaceholder { get; }
    public bool AllowFiles { get; }
    public bool AllowSecrets { get; }
    /// <summary>Enabled rows with a name, for the count beside a tab's title.</summary>
    public int Count => Rows.Count(row => row.Enabled && row.Key.Length > 0);
    public string CountLabel => Count == 0 ? "" : Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

    public event Action? Changed;

    public void Load(IEnumerable<KeyValue> rows)
    {
        _loading = true;
        try
        {
            foreach (var row in Rows) row.Changed -= RowChanged;
            Rows.Clear();
            foreach (var row in rows) Add(KeyValueRowViewModel.From(row));
            AddBlank();
        }
        finally { _loading = false; }
        OnPropertyChanged(nameof(Count)); OnPropertyChanged(nameof(CountLabel));
    }

    public List<KeyValue> ToModels() => Rows.Where(row => !row.IsBlank).Select(row => row.ToModel()).ToList();

    [RelayCommand]
    private void Remove(KeyValueRowViewModel? row)
    {
        if (row is null || ReferenceEquals(row, Rows.LastOrDefault()) && row.IsBlank) return;
        row.Changed -= RowChanged;
        Rows.Remove(row);
        if (Rows.Count == 0 || !Rows[^1].IsBlank) AddBlank();
        Notify();
    }

    [RelayCommand]
    private async Task BrowseFileAsync(KeyValueRowViewModel? row)
    {
        if (row is null || _pickFile is null) return;
        if (await _pickFile() is { } path) { row.IsFile = true; row.Value = path; if (row.Key.Length == 0) row.Key = System.IO.Path.GetFileNameWithoutExtension(path); }
    }

    private void Add(KeyValueRowViewModel row)
    {
        row.Changed += RowChanged;
        Rows.Add(row);
    }

    private void AddBlank() => Add(new KeyValueRowViewModel());

    private void RowChanged(KeyValueRowViewModel row)
    {
        if (_loading) return;
        if (ReferenceEquals(row, Rows.LastOrDefault()) && !row.IsBlank) AddBlank();
        Notify();
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(Count)); OnPropertyChanged(nameof(CountLabel));
        Changed?.Invoke();
    }
}

/// <summary>
/// Asks the authorization server for a token with the settings shown, for the auth editor's "Get new token". Null when
/// nothing was obtained; the owner has then said why.
/// </summary>
public delegate Task<OAuthToken?> OAuthTokenRequester(OAuthSettings settings, CancellationToken cancellationToken);

/// <summary>How a request or collection signs in.</summary>
public sealed partial class AuthEditorViewModel : ObservableObject
{
    private OAuthTokenRequester? _requestToken;
    private bool _quiet;

    public AuthEditorViewModel(bool allowInherit, OAuthTokenRequester? requestToken = null)
    {
        _requestToken = requestToken;
        Kinds = allowInherit
            ? [new(AuthKind.Inherit, "Inherit from collection", "Uses the collection's sign-in."), .. Common]
            : Common;
    }

    private static readonly Choice<AuthKind>[] Common =
    [
        new(AuthKind.None, "No auth", "Sends no credentials."),
        new(AuthKind.Bearer, "Bearer token", "Sends Authorization: Bearer and the token. Use {{variables}} to keep tokens out of requests."),
        new(AuthKind.Basic, "Basic auth", "Sends the user name and password, base64-encoded, in Authorization."),
        new(AuthKind.ApiKey, "API key", "Sends a key in a header or the query string."),
        new(AuthKind.OAuth2, "OAuth 2.0", "Gets a token from the authorization server, sends it as a bearer token, and renews it when it expires."),
    ];

    public IReadOnlyList<Choice<AuthKind>> Kinds { get; }
    public IReadOnlyList<Choice<ApiKeyLocation>> KeyLocations { get; } = [new(ApiKeyLocation.Header, "Header"), new(ApiKeyLocation.Query, "Query parameter")];
    public IReadOnlyList<Choice<OAuthGrant>> Grants { get; } =
    [
        new(OAuthGrant.AuthorizationCode, "Authorization code (with PKCE)", "You sign in in the browser; WpfStudio listens on 127.0.0.1 for the answer, once, for up to five minutes."),
        new(OAuthGrant.ClientCredentials, "Client credentials", "The application signs in as itself with its client id and secret. No user is involved."),
        new(OAuthGrant.Password, "Password", "A user name and password are exchanged for a token. Only for servers that still allow it."),
    ];
    public IReadOnlyList<Choice<OAuthClientAuthentication>> ClientAuthentications { get; } =
    [
        new(OAuthClientAuthentication.BasicHeader, "Send as Basic auth header"), new(OAuthClientAuthentication.Body, "Send in the request body"),
    ];
    public IReadOnlyList<string> RedirectUris => OAuthDefaults.RedirectUris;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Explanation))] public partial AuthKind Kind { get; set; } = AuthKind.None;
    [ObservableProperty] public partial string Token { get; set; } = "";
    [ObservableProperty] public partial string UserName { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string KeyName { get; set; } = "X-API-Key";
    [ObservableProperty] public partial string KeyValue { get; set; } = "";
    [ObservableProperty] public partial ApiKeyLocation KeyLocation { get; set; } = ApiKeyLocation.Header;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(GrantExplanation), nameof(IsAuthorizationCode), nameof(IsPasswordGrant))] public partial OAuthGrant Grant { get; set; } = OAuthGrant.AuthorizationCode;
    [ObservableProperty] public partial string TokenUrl { get; set; } = "";
    [ObservableProperty] public partial string AuthorizationUrl { get; set; } = "";
    [ObservableProperty] public partial string ClientId { get; set; } = "";
    [ObservableProperty] public partial string ClientSecret { get; set; } = "";
    [ObservableProperty] public partial string Scopes { get; set; } = "";
    [ObservableProperty] public partial string Audience { get; set; } = "";
    [ObservableProperty] public partial OAuthClientAuthentication ClientAuthentication { get; set; } = OAuthClientAuthentication.BasicHeader;
    [ObservableProperty] public partial string OAuthUserName { get; set; } = "";
    [ObservableProperty] public partial string OAuthPassword { get; set; } = "";
    [ObservableProperty] public partial string RedirectUri { get; set; } = OAuthDefaults.RedirectUri;
    /// <summary>The token in use: kept with the request or collection, protected on disk like the other credentials.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasToken), nameof(TokenStatus)), NotifyCanExecuteChangedFor(nameof(ClearTokenCommand))] public partial OAuthToken? CurrentToken { get; set; }

    public string Explanation => Kinds.FirstOrDefault(choice => choice.Value == Kind)?.Description ?? "";
    public string GrantExplanation => Grants.FirstOrDefault(choice => choice.Value == Grant)?.Description ?? "";
    public bool IsAuthorizationCode => Grant == OAuthGrant.AuthorizationCode;
    public bool IsPasswordGrant => Grant == OAuthGrant.Password;
    public bool HasToken => CurrentToken is { AccessToken.Length: > 0 };
    public bool CanRequestToken => _requestToken is not null;
    /// <summary>"No token yet", "Expires in 42 minutes", "Expired; renewed on the next send".</summary>
    public string TokenStatus => WpfStudio.Api.Requests.OAuthClient.DescribeExpiry(CurrentToken, DateTimeOffset.Now);
    public event Action? Changed;

    /// <summary>Lets an editor made before its owner was known get tokens.</summary>
    internal void Connect(OAuthTokenRequester requestToken) { _requestToken = requestToken; OnPropertyChanged(nameof(CanRequestToken)); }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_quiet || e.PropertyName is nameof(Explanation) or nameof(GrantExplanation) or nameof(IsAuthorizationCode) or nameof(IsPasswordGrant) or nameof(HasToken) or nameof(TokenStatus) or nameof(CanRequestToken)) return;
        Changed?.Invoke();
    }

    public void Load(ApiAuth auth)
    {
        Kind = auth.Kind; Token = auth.Token; UserName = auth.UserName; Password = auth.Password; KeyName = auth.KeyName; KeyValue = auth.KeyValue; KeyLocation = auth.KeyLocation;
        var oauth = auth.OAuth ?? new OAuthSettings { Grant = OAuthGrant.AuthorizationCode };
        Grant = oauth.Grant; TokenUrl = oauth.TokenUrl; AuthorizationUrl = oauth.AuthorizationUrl; ClientId = oauth.ClientId; ClientSecret = oauth.ClientSecret; Scopes = oauth.Scopes;
        Audience = oauth.Audience; ClientAuthentication = oauth.ClientAuthentication; OAuthUserName = oauth.UserName; OAuthPassword = oauth.Password; RedirectUri = oauth.RedirectUri;
        CurrentToken = oauth.Token;
    }

    public ApiAuth ToModel() => new()
    {
        Kind = Kind, Token = Token, UserName = UserName, Password = Password, KeyName = KeyName, KeyValue = KeyValue, KeyLocation = KeyLocation,
        // OAuth settings are kept while another kind is chosen, so switching back does not lose them.
        OAuth = Kind == AuthKind.OAuth2 || HasOAuthSettings ? ToOAuth() : null,
    };

    private bool HasOAuthSettings => TokenUrl.Length > 0 || AuthorizationUrl.Length > 0 || ClientId.Length > 0 || CurrentToken is not null;

    private OAuthSettings ToOAuth() => new()
    {
        Grant = Grant, TokenUrl = TokenUrl.Trim(), AuthorizationUrl = AuthorizationUrl.Trim(), ClientId = ClientId.Trim(), ClientSecret = ClientSecret, Scopes = Scopes.Trim(),
        Audience = Audience.Trim(), ClientAuthentication = ClientAuthentication, UserName = OAuthUserName, Password = OAuthPassword,
        RedirectUri = RedirectUri.Trim().Length > 0 ? RedirectUri.Trim() : OAuthDefaults.RedirectUri,
        Token = CurrentToken is null ? null : WpfStudio.Api.Models.ApiJson.Clone(CurrentToken),
    };

    /// <summary>A token renewed while sending: shown here without marking the request as edited.</summary>
    internal void TokenRenewed(OAuthToken? token)
    {
        _quiet = true;
        try { CurrentToken = token; }
        finally { _quiet = false; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_requestToken is null) return;
        if (await _requestToken(ToOAuth(), cancellationToken) is { } token) CurrentToken = token;
    }

    [RelayCommand(CanExecute = nameof(HasToken))]
    private void ClearToken() => CurrentToken = null;

    /// <summary>Re-reads the expiry, which moves with the clock.</summary>
    internal void RefreshStatus() => OnPropertyChanged(nameof(TokenStatus));
}

/// <summary>Which proxy a request or collection uses instead of the one in Settings.</summary>
public sealed partial class ProxyEditorViewModel : ObservableObject
{
    private readonly bool _forRequest;

    public ProxyEditorViewModel(bool forRequest)
    {
        _forRequest = forRequest;
        Modes =
        [
            new(ProxyOverrideMode.Inherit, forRequest ? "Inherit (collection, then Settings)" : "Use Settings › Network", forRequest
                ? "Uses the collection's proxy, or the one in Settings › Network when the collection does not choose one."
                : "Uses the proxy chosen in Settings › Network."),
            new(ProxyOverrideMode.System, "System proxy", "Uses the proxy Windows is configured with, whatever Settings says."),
            new(ProxyOverrideMode.None, "No proxy", "Connects straight to the server, whatever Settings says."),
            new(ProxyOverrideMode.Custom, "Custom proxy", "Sends through the proxy server below."),
        ];
    }

    public IReadOnlyList<Choice<ProxyOverrideMode>> Modes { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Explanation), nameof(IsCustom), nameof(HasCredentials))] public partial ProxyOverrideMode Mode { get; set; } = ProxyOverrideMode.Inherit;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AddressError))] public partial string Address { get; set; } = "";
    [ObservableProperty] public partial string Bypass { get; set; } = "";
    [ObservableProperty] public partial bool BypassLocalAddresses { get; set; } = true;
    [ObservableProperty] public partial bool UseDefaultCredentials { get; set; }
    [ObservableProperty] public partial string UserName { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    /// <summary>Where requests go now, worked out by the owner from Settings, the collection and this choice.</summary>
    [ObservableProperty] public partial string Effective { get; set; } = "";

    public bool IsCustom => Mode == ProxyOverrideMode.Custom;
    public bool HasCredentials => Mode is ProxyOverrideMode.Custom or ProxyOverrideMode.System;
    public string Explanation => Modes.FirstOrDefault(choice => choice.Value == Mode)?.Description ?? "";
    public string AddressError => IsCustom && !ProxyConfiguration.TryParseAddress(Address, out _, out var error) ? error : "";
    public string Scope => _forRequest ? "this request" : "every request in this collection";
    public event Action? Changed;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(Effective) or nameof(Explanation) or nameof(AddressError) or nameof(IsCustom) or nameof(HasCredentials))) Changed?.Invoke();
        if (e.PropertyName == nameof(Mode)) OnPropertyChanged(nameof(AddressError));
    }

    public void Load(ProxyOverride proxy)
    {
        Mode = proxy.Mode; Address = proxy.Address; Bypass = proxy.Bypass; BypassLocalAddresses = proxy.BypassLocalAddresses;
        UseDefaultCredentials = proxy.UseDefaultCredentials; UserName = proxy.UserName; Password = proxy.Password;
    }

    public ProxyOverride ToModel() => new()
    {
        Mode = Mode, Address = Address, Bypass = Bypass, BypassLocalAddresses = BypassLocalAddresses, UseDefaultCredentials = UseDefaultCredentials, UserName = UserName, Password = Password,
    };

    public void Describe(EffectiveProxy proxy) => Effective = proxy.Describe();
}

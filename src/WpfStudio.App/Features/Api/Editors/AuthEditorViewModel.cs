using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// How a request or collection signs in. Every observable property is an edit, sent as a <see cref="RequestEditedMessage"/>.
/// </summary>
[NotifyPropertyChangedRecipients]
public sealed partial class AuthEditorViewModel : ObservableRecipient
{
    /// <summary>
    /// Makes the editor. Without <paramref name="requestToken"/> it cannot get an OAuth token itself.
    /// </summary>
    public AuthEditorViewModel(
        IMessenger messenger,
        EditorTarget target,
        OAuthTokenRequester? requestToken = null)
        : base(messenger)
    {
        Kinds = AuthChoices.KindsFor(target);
        OAuth = new OAuthEditorViewModel(messenger, requestToken);
    }

    /// <summary>
    /// The kinds to choose from. Only a request can inherit its collection's.
    /// </summary>
    public IReadOnlyList<Choice<AuthKind>> Kinds { get; }

    /// <summary>
    /// Where an API key can be sent.
    /// </summary>
    public IReadOnlyList<Choice<ApiKeyLocation>> KeyLocations => AuthChoices.KeyLocations;

    /// <summary>
    /// The settings and token of an OAuth sign-in, kept while another kind is chosen.
    /// </summary>
    public OAuthEditorViewModel OAuth { get; }

    /// <summary>
    /// The chosen kind, which decides which of the other settings are sent.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Explanation))]
    public partial AuthKind Kind { get; set; } = AuthKind.None;

    /// <summary>
    /// The bearer token, which can hold variables.
    /// </summary>
    [ObservableProperty]
    public partial string Token { get; set; } = "";

    /// <summary>
    /// The user name for Basic auth.
    /// </summary>
    [ObservableProperty]
    public partial string UserName { get; set; } = "";

    /// <summary>
    /// The password for Basic auth.
    /// </summary>
    [ObservableProperty]
    public partial string Password { get; set; } = "";

    /// <summary>
    /// The header or query parameter an API key is sent in.
    /// </summary>
    [ObservableProperty]
    public partial string KeyName { get; set; } = "X-API-Key";

    /// <summary>
    /// The API key itself, which can hold variables.
    /// </summary>
    [ObservableProperty]
    public partial string KeyValue { get; set; } = "";

    /// <summary>
    /// Whether an API key goes in a header or in the query string.
    /// </summary>
    [ObservableProperty]
    public partial ApiKeyLocation KeyLocation { get; set; } = ApiKeyLocation.Header;

    /// <summary>
    /// What the chosen kind sends, in a sentence.
    /// </summary>
    public string Explanation => Kinds.FirstOrDefault(choice => choice.Value == Kind)?.Description ?? "";

    /// <summary>
    /// Shows a saved sign-in.
    /// </summary>
    public void Load(ApiAuth auth)
    {
        Kind = auth.Kind;
        Token = auth.Token;
        UserName = auth.UserName;
        Password = auth.Password;
        KeyName = auth.KeyName;
        KeyValue = auth.KeyValue;
        KeyLocation = auth.KeyLocation;
        OAuth.Load(auth.OAuth);
    }

    /// <summary>
    /// The sign-in as it is saved and sent.
    /// </summary>
    public ApiAuth ToModel() => new()
    {
        Kind = Kind,
        Token = Token,
        UserName = UserName,
        Password = Password,
        KeyName = KeyName,
        KeyValue = KeyValue,
        KeyLocation = KeyLocation,
        OAuth = Kind == AuthKind.OAuth2 || OAuth.HasSettings ? OAuth.ToModel() : null,
    };

    internal void TokenRenewed(OAuthToken? token) => OAuth.TokenRenewed(token);

    internal void RefreshStatus() => OAuth.RefreshStatus();

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName) =>
        Messenger.Send<RequestEditedMessage>();
}

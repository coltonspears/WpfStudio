using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// How a request is sent (its timeout, redirects, certificates and cookies) and the notes kept with it.
/// Every property is an edit of the request, sent as a <see cref="RequestEditedMessage"/>.
/// </summary>
[NotifyPropertyChangedRecipients]
public sealed partial class RequestSettingsViewModel(IMessenger messenger) : ObservableRecipient(messenger)
{
    /// <summary>
    /// How long to wait for the whole response. 0 waits as long as it takes.
    /// </summary>
    [ObservableProperty]
    public partial int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// A redirect is followed instead of being shown as the response.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldFollowRedirects { get; set; } = true;

    /// <summary>
    /// A server whose certificate is not trusted is refused.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldVerifyCertificates { get; set; } = true;

    /// <summary>
    /// Cookies a server sets are sent back to it.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldUseCookies { get; set; } = true;

    /// <summary>
    /// What the request is for, shown in its Docs section.
    /// </summary>
    [ObservableProperty]
    public partial string Description { get; set; } = "";

    /// <summary>
    /// Shows a request's saved settings and notes.
    /// </summary>
    public void Load(RequestSettings settings, string description)
    {
        TimeoutSeconds = settings.TimeoutSeconds;
        ShouldFollowRedirects = settings.FollowRedirects;
        ShouldVerifyCertificates = settings.VerifyCertificates;
        ShouldUseCookies = settings.UseCookies;
        Description = description;
    }

    /// <summary>
    /// The settings as saved; <see cref="Description"/> is kept on the request itself.
    /// </summary>
    public RequestSettings ToModel() => new()
    {
        TimeoutSeconds = Math.Max(0, TimeoutSeconds),
        FollowRedirects = ShouldFollowRedirects,
        VerifyCertificates = ShouldVerifyCertificates,
        UseCookies = ShouldUseCookies,
    };

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName) =>
        Messenger.Send<RequestEditedMessage>();
}

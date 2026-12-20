using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Export;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>Request transport settings, documentation description, and snippet copy preferences for an open request tab.</summary>
public sealed partial class RequestSettingsViewModel : ObservableObject
{
    private readonly IMessenger _messenger;
    private bool _loading;

    internal RequestSettingsViewModel(IMessenger messenger)
    {
        _messenger = messenger;
    }

    public IReadOnlyList<Choice<SnippetTarget>> SnippetTargets { get; } = RequestSnippets.Targets
        .Select(entry => new Choice<SnippetTarget>(entry.Target, entry.Label))
        .ToArray();

    [ObservableProperty]
    public partial int TimeoutSeconds { get; set; } = 100;

    [ObservableProperty]
    public partial bool FollowRedirects { get; set; } = true;

    [ObservableProperty]
    public partial bool VerifyCertificates { get; set; } = true;

    [ObservableProperty]
    public partial bool UseCookies { get; set; } = true;

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    /// <summary>The language chosen in "Copy as".</summary>
    [ObservableProperty]
    public partial SnippetTarget CopyTarget { get; set; } = SnippetTarget.CurlBash;

    /// <summary>Whether "Copy as" includes credentials instead of leaving placeholders.</summary>
    [ObservableProperty]
    public partial bool CopyWithCredentials { get; set; }

    internal void Load(ApiRequest request)
    {
        _loading = true;
        try
        {
            Description = request.Description;
            TimeoutSeconds = request.Settings.TimeoutSeconds;
            FollowRedirects = request.Settings.FollowRedirects;
            VerifyCertificates = request.Settings.VerifyCertificates;
            UseCookies = request.Settings.UseCookies;
        }
        finally
        {
            _loading = false;
        }
    }

    internal RequestSettings ToModel() => new()
    {
        TimeoutSeconds = Math.Max(0, TimeoutSeconds),
        FollowRedirects = FollowRedirects,
        VerifyCertificates = VerifyCertificates,
        UseCookies = UseCookies,
    };

    partial void OnTimeoutSecondsChanged(int value)
    {
        NotifyEdited();
    }

    partial void OnFollowRedirectsChanged(bool value)
    {
        NotifyEdited();
    }

    partial void OnVerifyCertificatesChanged(bool value)
    {
        NotifyEdited();
    }

    partial void OnUseCookiesChanged(bool value)
    {
        NotifyEdited();
    }

    partial void OnDescriptionChanged(string value)
    {
        NotifyEdited();
    }

    private void NotifyEdited()
    {
        if (_loading)
        {
            return;
        }

        _messenger.Send(new RequestSettingsEditedMessage(this));
    }
}

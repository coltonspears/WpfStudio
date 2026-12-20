using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.App.Features.Api;

/// <summary>Which proxy a request or collection uses instead of the one in Settings.</summary>
public sealed partial class ProxyEditorViewModel : ObservableObject
{
    private readonly bool _forRequest;
    private readonly IMessenger _messenger;

    public ProxyEditorViewModel(
        bool forRequest,
        IMessenger? messenger = null)
    {
        _forRequest = forRequest;
        _messenger = messenger ?? new WeakReferenceMessenger();
        Modes =
        [
            new(
                ProxyOverrideMode.Inherit,
                forRequest ? "Inherit (collection, then Settings)" : "Use Settings › Network",
                forRequest
                    ? "Uses the collection's proxy, or the one in Settings › Network when the collection does not choose one."
                    : "Uses the proxy chosen in Settings › Network."),
            new(ProxyOverrideMode.System, "System proxy", "Uses the proxy Windows is configured with, whatever Settings says."),
            new(ProxyOverrideMode.None, "No proxy", "Connects straight to the server, whatever Settings says."),
            new(ProxyOverrideMode.Custom, "Custom proxy", "Sends through the proxy server below."),
        ];
    }

    public IReadOnlyList<Choice<ProxyOverrideMode>> Modes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Explanation))]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    [NotifyPropertyChangedFor(nameof(HasCredentials))]
    [NotifyPropertyChangedFor(nameof(AddressError))]
    public partial ProxyOverrideMode Mode { get; set; } = ProxyOverrideMode.Inherit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddressError))]
    public partial string Address { get; set; } = "";

    [ObservableProperty]
    public partial string Bypass { get; set; } = "";

    [ObservableProperty]
    public partial bool BypassLocalAddresses { get; set; } = true;

    [ObservableProperty]
    public partial bool UseDefaultCredentials { get; set; }

    [ObservableProperty]
    public partial string UserName { get; set; } = "";

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    /// <summary>Where requests go now, worked out by the owner from Settings, the collection, and this choice.</summary>
    [ObservableProperty]
    public partial string Effective { get; set; } = "";

    public bool IsCustom => Mode == ProxyOverrideMode.Custom;

    public bool HasCredentials => Mode is ProxyOverrideMode.Custom or ProxyOverrideMode.System;

    public string Explanation => Modes.FirstOrDefault(choice => choice.Value == Mode)?.Description ?? "";

    public string AddressError => IsCustom && !ProxyConfiguration.TryParseAddress(Address, out _, out var error)
        ? error
        : "";

    public string Scope => _forRequest ? "this request" : "every request in this collection";

    public void Load(ProxyOverride proxy)
    {
        Mode = proxy.Mode;
        Address = proxy.Address;
        Bypass = proxy.Bypass;
        BypassLocalAddresses = proxy.BypassLocalAddresses;
        UseDefaultCredentials = proxy.UseDefaultCredentials;
        UserName = proxy.UserName;
        Password = proxy.Password;
    }

    public ProxyOverride ToModel() => new()
    {
        Mode = Mode,
        Address = Address,
        Bypass = Bypass,
        BypassLocalAddresses = BypassLocalAddresses,
        UseDefaultCredentials = UseDefaultCredentials,
        UserName = UserName,
        Password = Password,
    };

    public void Describe(EffectiveProxy proxy)
    {
        Effective = proxy.Describe();
    }

    partial void OnModeChanged(ProxyOverrideMode value)
    {
        NotifyChanged();
    }

    partial void OnAddressChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnBypassChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnBypassLocalAddressesChanged(bool value)
    {
        NotifyChanged();
    }

    partial void OnUseDefaultCredentialsChanged(bool value)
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

    private void NotifyChanged()
    {
        _messenger.Send(new ProxyChangedMessage(this));
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Which proxy a request or collection uses instead of the one in Settings. Every edit of the choice is sent as a
/// <see cref="ProxyEditedMessage"/>, so that the owner works out <see cref="Effective"/> again.
/// </summary>
public sealed partial class ProxyEditorViewModel(IMessenger messenger, EditorTarget target) : ObservableRecipient(messenger)
{
    /// <summary>
    /// The proxies to choose from. The first one leaves the choice to the collection or to Settings.
    /// </summary>
    public IReadOnlyList<Choice<ProxyOverrideMode>> Modes { get; } =
    [
        InheritFor(target),
        new(ProxyOverrideMode.System, "System proxy", "Uses the proxy Windows is configured with, whatever Settings says."),
        new(ProxyOverrideMode.None, "No proxy", "Connects straight to the server, whatever Settings says."),
        new(ProxyOverrideMode.Custom, "Custom proxy", "Sends through the proxy server below."),
    ];

    /// <summary>
    /// The chosen proxy, which decides which of the other settings are used.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(Explanation))]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    [NotifyPropertyChangedFor(nameof(HasCredentials))]
    [NotifyPropertyChangedFor(nameof(AddressError))]
    public partial ProxyOverrideMode Mode { get; set; } = ProxyOverrideMode.Inherit;

    /// <summary>
    /// The custom proxy's address and port.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(AddressError))]
    public partial string Address { get; set; } = "";

    /// <summary>
    /// The hosts reached without the custom proxy, separated by semicolons.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Bypass { get; set; } = "";

    /// <summary>
    /// Local addresses are reached without the custom proxy.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool ShouldBypassLocalAddresses { get; set; } = true;

    /// <summary>
    /// The proxy is signed in to as the Windows user instead of with a user name and password.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool ShouldUseDefaultCredentials { get; set; }

    /// <summary>
    /// The user name for the proxy, empty when it asks for none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string UserName { get; set; } = "";

    /// <summary>
    /// The password for the proxy.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Password { get; set; } = "";

    /// <summary>
    /// Where requests go now, worked out by the owner from Settings, the collection and this choice. Not an edit.
    /// </summary>
    [ObservableProperty]
    public partial string Effective { get; set; } = "";

    /// <summary>
    /// The proxy is typed here, so its address is needed.
    /// </summary>
    public bool IsCustom => Mode == ProxyOverrideMode.Custom;

    /// <summary>
    /// The chosen proxy can ask for a sign-in.
    /// </summary>
    public bool HasCredentials => Mode is ProxyOverrideMode.Custom or ProxyOverrideMode.System;

    /// <summary>
    /// What the chosen proxy means, in a sentence.
    /// </summary>
    public string Explanation => Modes.FirstOrDefault(choice => choice.Value == Mode)?.Description ?? "";

    /// <summary>
    /// What is wrong with the custom proxy's address, or empty.
    /// </summary>
    public string AddressError => IsCustom && !ProxyConfiguration.TryParseAddress(Address, out _, out var error) ? error : "";

    /// <summary>
    /// What the proxy is chosen for, as the title reads it.
    /// </summary>
    public string Scope => target == EditorTarget.Request ? "this request" : "every request in this collection";

    /// <summary>
    /// Shows a saved choice.
    /// </summary>
    public void Load(ProxyOverride proxy)
    {
        Mode = proxy.Mode;
        Address = proxy.Address;
        Bypass = proxy.Bypass;
        ShouldBypassLocalAddresses = proxy.BypassLocalAddresses;
        ShouldUseDefaultCredentials = proxy.UseDefaultCredentials;
        UserName = proxy.UserName;
        Password = proxy.Password;
    }

    /// <summary>
    /// The choice as it is saved and used.
    /// </summary>
    public ProxyOverride ToModel() => new()
    {
        Mode = Mode,
        Address = Address,
        Bypass = Bypass,
        BypassLocalAddresses = ShouldBypassLocalAddresses,
        UseDefaultCredentials = ShouldUseDefaultCredentials,
        UserName = UserName,
        Password = Password,
    };

    /// <summary>
    /// Says where requests go now.
    /// </summary>
    public void Describe(EffectiveProxy proxy) => Effective = proxy.Describe();

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName) =>
        Messenger.Send<ProxyEditedMessage>();

    private static Choice<ProxyOverrideMode> InheritFor(EditorTarget target) => target == EditorTarget.Request
        ? new(
            ProxyOverrideMode.Inherit,
            "Inherit (collection, then Settings)",
            "Uses the collection's proxy, or the one in Settings › Network when the collection does not choose one.")
        : new(ProxyOverrideMode.Inherit, "Use Settings › Network", "Uses the proxy chosen in Settings › Network.");
}

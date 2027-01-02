using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Options;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// What extensions made for WpfStudio are connected to.
/// </summary>
/// <param name="Window">What their constructors can ask for.</param>
/// <param name="Registry">Takes their commands, panes and pages of settings.</param>
/// <param name="Helpers">Takes what they know about code.</param>
/// <param name="Troubles">Is told what goes wrong.</param>
/// <param name="Messenger">Is told of what they add.</param>
/// <param name="Options">Where their settings are kept.</param>
internal sealed record StudioParts(
    WindowServices Window,
    IContributionRegistry Registry,
    ICodeHelperTable Helpers,
    ITroubles Troubles,
    IMessenger Messenger,
    IOptions<ExtensionHostOptions> Options);

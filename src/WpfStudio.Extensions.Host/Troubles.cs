using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Names the extension to which a failure belongs.
/// </summary>
/// <param name="messenger">Passes it on.</param>
internal sealed class Troubles(IMessenger messenger) : ITroubles
{
    /// <inheritdoc/>
    public void Tell(object? source, Exception error) =>
        messenger.Send(new ExtensionTroubleMessage(Owners.Of(error) ?? source as string ?? Owners.Of(source?.GetType().Assembly) ?? "An extension", error));
}

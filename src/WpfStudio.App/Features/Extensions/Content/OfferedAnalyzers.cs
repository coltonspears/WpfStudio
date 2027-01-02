using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Content;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Extensions.Content;

/// <summary>
/// Gives the language service the analyzers and code fixes of extensions.
/// </summary>
public sealed class OfferedAnalyzers : ObservableRecipient, ISessionPart, IRecipient<ExtensionFilesAddedMessage>
{
    private readonly IExtensionFiles _files;
    private readonly WorkspaceClient _workspace;

    /// <summary>
    /// Creates the part.
    /// </summary>
    /// <param name="files">The files of extensions.</param>
    /// <param name="workspace">The language service.</param>
    /// <param name="messenger">Tells of extensions that come later.</param>
    public OfferedAnalyzers(IExtensionFiles files, WorkspaceClient workspace, IMessenger messenger)
        : base(messenger)
    {
        _files = files;
        _workspace = workspace;
    }

    /// <inheritdoc/>
    public void Begin()
    {
        Offer();
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(ExtensionFilesAddedMessage message) => Offer();

    // A load can be under way, and the language service takes them once it is done.
    private void Offer() => _workspace
        .SetExtensionAnalyzersAsync(new ExtensionAnalyzersRequest(_files.Analyzers))
        .Forget(error => Messenger.Send(new ExtensionTroubleMessage("", error)));
}

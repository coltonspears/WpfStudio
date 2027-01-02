using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text;
using WpfStudio.Extensions.Content;

namespace WpfStudio.App.Features.Extensions.Content;

/// <summary>
/// Gives the editors the snippets of extensions.
/// </summary>
public sealed class OfferedSnippets : ObservableRecipient, ISessionPart, IRecipient<ExtensionFilesAddedMessage>
{
    private readonly ShellViewModel _shell;
    private readonly IExtensionFiles _files;

    /// <summary>
    /// Creates the part.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="files">The files of extensions.</param>
    /// <param name="messenger">Tells of extensions that come later.</param>
    public OfferedSnippets(ShellViewModel shell, IExtensionFiles files, IMessenger messenger)
        : base(messenger)
    {
        _shell = shell;
        _files = files;
    }

    /// <inheritdoc/>
    public void Begin()
    {
        Offer();
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(ExtensionFilesAddedMessage message) => Offer();

    // A folder for another language would only be reported as unreadable, file by file.
    private void Offer() => _shell.Snippets.SetExtensionFolders(
    [
        .. _files.Snippets
            .Where(snippets => UserSnippets.Supports(snippets.Language))
            .Select(snippets => snippets.Folder)
    ]);
}

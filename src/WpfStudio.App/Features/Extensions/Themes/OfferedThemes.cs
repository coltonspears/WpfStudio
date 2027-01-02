using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.Services;
using WpfStudio.Extensions.Content;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// Gives the window the color themes of extensions.
/// </summary>
public sealed class OfferedThemes : ObservableRecipient, ISessionPart, IRecipient<ExtensionFilesAddedMessage>
{
    private readonly IExtensionFiles _files;
    private readonly IThemeService _themes;

    /// <summary>
    /// Creates the part.
    /// </summary>
    /// <param name="files">The files of extensions.</param>
    /// <param name="themes">The window's themes.</param>
    /// <param name="messenger">Tells of extensions that come later.</param>
    public OfferedThemes(IExtensionFiles files, IThemeService themes, IMessenger messenger)
        : base(messenger)
    {
        _files = files;
        _themes = themes;
    }

    /// <inheritdoc/>
    public void Begin()
    {
        Offer();
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(ExtensionFilesAddedMessage message) => Offer();

    private void Offer() => _themes.Offer([.. _files.Themes.Where(theme => theme.Name.Length > 0).Select(ThemeTranslator.Translate)]);
}

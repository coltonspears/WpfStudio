using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Supplies what runs when something of an extension is used for the first time.
/// </summary>
public interface IExtensionHandlers
{
    /// <summary>
    /// What runs a command.
    /// </summary>
    ICommandHandler ForCommand(PackageCommand command);

    /// <summary>
    /// What makes a tool window's content.
    /// </summary>
    IPaneHandler ForPane(ToolWindowRegistration toolWindow);

    /// <summary>
    /// What makes a page of settings.
    /// </summary>
    IOptionsPageHandler ForOptionsPage(OptionsPageRegistration page);

    /// <summary>
    /// What makes the page for settings that a file describes.
    /// </summary>
    IOptionsPageHandler ForSettings(DeclaredCategory category);
}

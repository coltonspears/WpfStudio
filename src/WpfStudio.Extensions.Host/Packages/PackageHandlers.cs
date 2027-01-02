using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.Settings.Unified;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Connects what an extension adds to the window with the packages that do the work.
/// </summary>
/// <param name="packages">The extension's packages.</param>
/// <param name="settings">The values of the settings that it describes in a file.</param>
/// <param name="menu">Answers for the commands of a menu that the extension opens itself.</param>
internal sealed class PackageHandlers(IReadOnlyList<RunningPackage> packages, IUnifiedStore settings, MenuTarget menu) : IExtensionHandlers
{
    /// <inheritdoc/>
    public ICommandHandler ForCommand(PackageCommand command) => new PackageCommandHandler(Of(command.Package), command, menu);

    /// <inheritdoc/>
    public IPaneHandler ForPane(ToolWindowRegistration toolWindow) => new ToolWindowHandler(Of(toolWindow.Package), toolWindow);

    /// <inheritdoc/>
    public IOptionsPageHandler ForOptionsPage(OptionsPageRegistration page) => new DialogPageHandler(Of(page.Package), page);

    /// <inheritdoc/>
    public IOptionsPageHandler ForSettings(DeclaredCategory category) => new DeclaredPageHandler(category, settings);

    private RunningPackage Of(Guid id) =>
        packages.FirstOrDefault(package => package.Id == id)
        ?? throw new InvalidOperationException($"The extension names a package {id} that it doesn't contain.");
}

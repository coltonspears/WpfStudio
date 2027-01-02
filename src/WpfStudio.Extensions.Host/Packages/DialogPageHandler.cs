using System.Windows.Forms.Integration;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Contributions.Settings;
using WpfStudio.Extensions.Registration;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Shows a page of a package's settings.
/// </summary>
/// <param name="package">The package.</param>
/// <param name="registration">What the extension says about the page.</param>
public sealed class DialogPageHandler(RunningPackage package, OptionsPageRegistration registration) : IOptionsPageHandler
{
    private DialogPage? _page;

    /// <inheritdoc/>
    public async Task<object> OpenAsync(CancellationToken cancellationToken = default)
    {
        var running = await package.StartAsync(cancellationToken);
        _page = running.FindDialogPage(TypeOf(running.GetType()));
        _page.Activate();

        return _page switch
        {
            UIElementDialogPage drawn                                     => drawn.ChildCore,
            { WindowCore: System.Windows.Forms.PropertyGrid grid }        => (object?)FormOf(grid) ?? new WindowsFormsHost { Child = PropertyGridColors.Apply(grid) },
            { WindowCore: System.Windows.Forms.Control control }          => new WindowsFormsHost { Child = control },
            _                                                             => throw new NotSupportedException("The page has no content that WpfStudio can show.")
        };
    }

    /// <inheritdoc/>
    public Task<bool> ApplyAsync(CancellationToken cancellationToken = default) => Task.FromResult(_page?.Apply() ?? true);

    /// <inheritdoc/>
    public Task CancelAsync(CancellationToken cancellationToken = default)
    {
        // What was typed is in the page's own properties, so reading the saved values again takes it back.
        _page?.LoadSettingsFromStorage();
        _page?.CloseCore();

        return Task.CompletedTask;
    }

    private static SettingsForm? FormOf(System.Windows.Forms.PropertyGrid grid) => grid.SelectedObject is { } settings ? PropertyForm.Of(settings) : null;

    private Type TypeOf(Type packageType)
    {
        var pages = (ProvideOptionPageAttribute[])packageType.GetCustomAttributes(typeof(ProvideOptionPageAttribute), true);

        return pages.FirstOrDefault(page => page.PageType.GUID == registration.Page)?.PageType
            ?? pages.FirstOrDefault(page => page.CategoryName == registration.Category && page.PageName == registration.Name)?.PageType
            ?? throw new InvalidOperationException($"{package.Extension} has no class for its settings page {registration.Name}.");
    }
}

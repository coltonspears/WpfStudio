using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Studio;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Registers what shows the entries of extensions in Solution Explorer.
/// </summary>
public static class ExplorerRowsEx
{
    /// <summary>
    /// Adds the rows and the menus that they open.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddExplorerRows(this IServiceCollection services)
    {
        services.AddSingleton<IIdeMenus, IdeMenus>();
        services.AddSingleton<ISessionPart, AddedEntries>();

        // Extensions made for WpfStudio add theirs while the window is open, the others are there from the start.
        services.AddSingleton(provider => new Lazy<IEnumerable<IExplorerEntries>>(
            () => provider.GetRequiredService<ICodeHelperTable>().After<IExplorerEntries>([.. provider.GetServices<IExplorerEntries>()])));

        return services;
    }
}

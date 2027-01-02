using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Explorer.Search;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Registers what lets Visual Studio extensions add to Solution Explorer.
/// </summary>
internal static class ExplorerEx
{
    /// <summary>
    /// Adds the translation of entries.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddExplorerEntries(this IServiceCollection services)
    {
        services.AddSingleton<IPartSource, TreeParts>();
        services.AddSingleton<ITreeProviders, TreeProviders>();
        services.AddSingleton<IRowItems, RowItems>();
        services.AddSingleton<EntryWorkshop>();
        services.AddSingleton<EntrySearch>();
        services.AddSingleton<IExplorerEntries, TranslatedEntries>();

        return services;
    }
}

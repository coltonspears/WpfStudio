using System.IO;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.Features.Extensions.Themes;
using WpfStudio.Core;
using WpfStudio.Core.Net;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Registers the support for Visual Studio extensions.
/// </summary>
public static class ExtensionsEx
{
    private const string ClientName = "extension-galleries";

    /// <summary>
    /// Adds the galleries, the installed extensions and their page.
    /// </summary>
    public static IServiceCollection AddExtensions(this IServiceCollection services)
    {
        services
            .AddHttpClient(ClientName, client => client.Timeout = TimeSpan.FromMinutes(10))
            .ConfigurePrimaryHttpMessageHandler(provider => new SocketsHttpHandler
            {
                Proxy = provider.GetRequiredService<StudioWebProxy>(),
                UseProxy = true
            });
        services
            .AddOptions<ExtensionPaths>()
            .Configure<IOptions<StudioPaths>>((paths, studio) =>
            {
                paths.Installed = Path.Combine(studio.Value.DataDirectory, "extensions");
                paths.Downloads = Path.Combine(studio.Value.DataDirectory, "downloads", "extensions");
                paths.StandIns = Directory.GetFiles(AppContext.BaseDirectory, "WpfStudio.VisualStudio*.dll");
            });
        services.AddSingleton<IGalleryCatalog>(provider => new GalleryCatalog(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName),
            provider.GetRequiredService<IOptions<ExtensionPaths>>()));
        services.AddSingleton<IGalleryFiles>(provider => new GalleryFiles(provider.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName)));
        services.AddSingleton<IExtensionPictures, ExtensionPictures>();
        services.AddSingleton<IExtensionStore, ExtensionStore>();
        services.AddSingleton<ICompatibilityChecker, CompatibilityChecker>();
        services.AddSingleton<IExtensionInstaller, ExtensionInstaller>();
        services.AddSingleton<GalleryDownloadViewModel>();
        services.AddSingleton<GalleryDetailsViewModel>();
        services.AddSingleton<GalleryViewModel>();
        services.AddSingleton<InstalledExtensionsViewModel>();
        services.AddSingleton<GallerySourcesViewModel>();
        services.AddSingleton<CompanionsViewModel>();
        services.AddSingleton<ExtensionsViewModel>();
        services.AddSingleton<IContributionRegistry, ContributionRegistry>();
        services.AddSingleton<ContributedCommandsViewModel>();
        services.AddSingleton<ExtensionPanesViewModel>();
        services.AddSingleton<ExtensionOptionsViewModel>();
        services.AddSingleton<ExtensionThemesViewModel>();
        services.AddSingleton<ExtensionProblems>();
        services.AddSingleton<InfoBarsViewModel>();
        services.AddSingleton<IIdeInfoBars>(provider => provider.GetRequiredService<InfoBarsViewModel>());
        services.AddSingleton<ExtensionAdditions>();
        services.AddExtensionSession();

        return services;
    }
}

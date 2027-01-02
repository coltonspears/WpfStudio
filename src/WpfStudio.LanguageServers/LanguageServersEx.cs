using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Helpers;
using WpfStudio.LanguageServers.Sessions;

namespace WpfStudio.LanguageServers;

/// <summary>
/// Adds the client for language servers.
/// </summary>
public static class LanguageServersEx
{
    /// <summary>
    /// Adds what talks to servers and what answers the editor with their help.
    /// </summary>
    /// <param name="services">The application's services.</param>
    public static IServiceCollection AddLanguageServers(this IServiceCollection services)
    {
        services.AddSingleton<IUiContext, UiContext>();
        services.AddSingleton<ServerServices>();
        services.AddSingleton<Sessions.LanguageServers>();
        services.AddSingleton<ILanguageServers>(provider => provider.GetRequiredService<Sessions.LanguageServers>());
        services.AddSingleton<IServerDirectory>(provider => provider.GetRequiredService<Sessions.LanguageServers>());
        services.AddSingleton<ICompletionHelper, CompletionHelper>();
        services.AddSingleton<IHoverHelper, HoverHelper>();
        services.AddSingleton<ISignatureHelper, SignatureHelper>();
        services.AddSingleton<IActionHelper, ActionHelper>();
        services.AddSingleton<IRegionHelper, RegionHelper>();
        services.AddSingleton<INavigationHelper, NavigationHelper>();
        services.AddSingleton<IRewriteHelper, RewriteHelper>();

        return services;
    }
}

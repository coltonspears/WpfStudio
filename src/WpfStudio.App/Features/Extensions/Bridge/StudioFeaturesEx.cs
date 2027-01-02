using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Agents;
using WpfStudio.Bridge;
using WpfStudio.Mcp;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Registers what extensions can use beyond what Visual Studio offers them.
/// </summary>
internal static class StudioFeaturesEx
{
    /// <summary>
    /// Adds the features.
    /// </summary>
    /// <param name="services">The application's services.</param>
    public static void AddStudioFeatures(this IServiceCollection services)
    {
        services.AddSingleton<IWpfHost>(provider => provider.GetRequiredService<IdeWpfMcpHost>());
        services.AddSingleton(provider => new Lazy<McpServerController>(provider.GetRequiredService<McpServerController>));
        services.AddSingleton<StudioAgentTools>();
        services.AddSingleton<IMcpToolProvider>(provider => provider.GetRequiredService<StudioAgentTools>());
        services.AddSingleton<IStudioFeature>(provider => provider.GetRequiredService<StudioAgentTools>());
        services.AddSingleton<IStudioFeature, StudioDesigner>();
        services.AddSingleton<IStudioFeature, StudioPreviews>();
        services.AddSingleton<IStudioFeature, StudioLiveApp>();
        services.AddSingleton<IStudioFeature, StudioBindingProblems>();
        services.AddSingleton<IStudioFeature, StudioTraces>();
        services.AddSingleton<IStudioFeature, StudioLineSuggestions>();
    }
}

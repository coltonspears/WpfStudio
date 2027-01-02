using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Bridge;
using WpfStudio.Bridge.Agents;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// What the window offers to the constructors of an extension made for WpfStudio.
/// </summary>
/// <param name="window">The window's own services.</param>
/// <param name="features">What WpfStudio can do beyond Visual Studio.</param>
internal sealed class WindowServices(IServiceProvider window, IEnumerable<IStudioFeature> features)
{
    // Everything that gives access to the window is an interface with this beginning.
    private const string WindowPrefix = "IIde";

    /// <summary>
    /// Where tools for coding agents go. Null when there is no server for them.
    /// </summary>
    public IAgentTools? AgentTools => features.OfType<IAgentTools>().FirstOrDefault();

    /// <summary>
    /// Adds the window's services to those of an extension.
    /// </summary>
    /// <param name="services">The extension's services.</param>
    public void AddTo(IServiceCollection services)
    {
        var offered = typeof(IStudioExtension).Assembly.ExportedTypes
            .Where(type => type.IsInterface && type.Name.StartsWith(WindowPrefix, StringComparison.Ordinal))
            .Append(typeof(IContributionRegistry))
            .Append(typeof(IMessenger));
        foreach (var type in offered)
        {
            if (window.GetService(type) is { } service)
            {
                // A container leaves objects alone that it was handed, so the end of an extension doesn't end the window's services.
                services.AddSingleton(type, service);
            }
        }

        foreach (var feature in features)
        {
            var contracts = feature
                .GetType()
                .GetInterfaces()
                .Where(type => type != typeof(IStudioFeature) && type.IsAssignableTo(typeof(IStudioFeature)));
            foreach (var type in contracts)
            {
                services.AddSingleton(type, feature);
            }
        }
    }
}

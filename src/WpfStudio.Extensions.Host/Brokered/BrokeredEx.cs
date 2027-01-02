using Microsoft.Extensions.DependencyInjection;
using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Shell.ServiceBroker;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Registers what lets extensions offer services to each other.
/// </summary>
internal static class BrokeredEx
{
    /// <summary>
    /// Adds the services.
    /// </summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddBrokeredServices(this IServiceCollection services)
    {
        services.AddSingleton<BrokeredServices>();
        services.AddSingleton<IBrokeredServiceContainer>(provider => provider.GetRequiredService<BrokeredServices>());
        services.AddSingleton<IServiceBroker>(provider => provider.GetRequiredService<BrokeredServices>());
        services.AddSingleton<IServicePromises>(provider => provider.GetRequiredService<BrokeredServices>());
        services.AddSingleton<IServiceSource, BrokeredSource>();

        return services;
    }
}

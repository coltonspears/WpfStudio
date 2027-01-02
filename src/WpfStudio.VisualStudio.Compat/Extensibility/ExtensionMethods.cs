using Microsoft.Extensions.DependencyInjection;
using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Reads what was active as the user started something, and offers services to other extensions.
/// </summary>
public static class ExtensionMethods
{
    public static Task<ITextViewSnapshot> GetActiveTextViewAsync(this IClientContext clientContext, CancellationToken cancellationToken) =>
        clientContext.Extensibility.Services.Editor.GetActiveAsync(cancellationToken);

    public static Task<Uri> GetSelectedPathAsync(this IClientContext clientContext, CancellationToken cancellationToken) =>
        Task.FromResult(new Uri(clientContext[ClientContextKey.Shell.ActiveSelectionUri]));

    public static void ProfferBrokeredService(
        this IServiceCollection serviceCollection,
        BrokeredServiceConfiguration configuration,
        ServiceRpcDescriptor descriptor,
        ExtensionCore.ProfferedServiceFactory factoryMethod = null) =>
        serviceCollection.AddSingleton(new ProfferedService(configuration, descriptor, factoryMethod));

    public static void ProfferBrokeredService<T>(this IServiceCollection serviceCollection)
        where T : IBrokeredService =>
        serviceCollection.ProfferBrokeredService(T.BrokeredServiceConfiguration, T.ServiceDescriptor);
}

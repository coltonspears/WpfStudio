using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// Takes the services that packages offer, and finds those of others.
/// </summary>
public interface IBrokeredServiceContainer
{
    IDisposable Proffer(ServiceRpcDescriptor serviceDescriptor, BrokeredServiceFactory factory);

    IDisposable Proffer(ServiceRpcDescriptor serviceDescriptor, AuthorizingBrokeredServiceFactory factory);

    IServiceBroker GetFullAccessServiceBroker();
}

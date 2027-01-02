using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// Makes a service for someone who asks for it.
/// </summary>
public delegate ValueTask<object> BrokeredServiceFactory(
    ServiceMoniker moniker,
    ServiceActivationOptions options,
    IServiceBroker serviceBroker,
    CancellationToken cancellationToken);

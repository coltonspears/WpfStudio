using Microsoft.ServiceHub.Framework;
using Microsoft.ServiceHub.Framework.Services;

namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// Makes a service that wants to know what its caller may do.
/// </summary>
public delegate ValueTask<object> AuthorizingBrokeredServiceFactory(
    ServiceMoniker moniker,
    ServiceActivationOptions options,
    IServiceBroker serviceBroker,
    AuthorizationServiceClient authorizationServiceClient,
    CancellationToken cancellationToken);

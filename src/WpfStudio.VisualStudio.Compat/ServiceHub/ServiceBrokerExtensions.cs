namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Shorter ways to ask for a service.
/// </summary>
public static class ServiceBrokerExtensions
{
    public static ValueTask<T> GetProxyAsync<T>(this IServiceBroker serviceBroker, ServiceRpcDescriptor serviceDescriptor, CancellationToken cancellationToken = default)
        where T : class =>
        serviceBroker.GetProxyAsync<T>(serviceDescriptor, options: default, cancellationToken);
}

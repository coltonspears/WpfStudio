using System.IO.Pipelines;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Finds the services that extensions offer to each other.
/// </summary>
public interface IServiceBroker
{
    event EventHandler<BrokeredServicesChangedEventArgs> AvailabilityChanged;

    ValueTask<T> GetProxyAsync<T>(ServiceRpcDescriptor serviceDescriptor, ServiceActivationOptions options = default, CancellationToken cancellationToken = default)
        where T : class;

    [Support(ApiSupport.Unsupported, "All extensions run in WpfStudio itself, so there are no streams between them.")]
    ValueTask<IDuplexPipe> GetPipeAsync(ServiceMoniker serviceMoniker, ServiceActivationOptions options = default, CancellationToken cancellationToken = default);
}

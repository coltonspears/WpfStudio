using Microsoft.VisualStudio.Shell.ServiceBroker;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Lets packages offer services and ask for those of others.
/// </summary>
/// <param name="container">The services.</param>
internal sealed class BrokeredSource(IBrokeredServiceContainer container) : IServiceSource
{
    /// <inheritdoc/>
    public IEnumerable<ProvidedService> Services { get; } =
        [new ProvidedService([typeof(SVsBrokeredServiceContainer), typeof(IBrokeredServiceContainer)], () => container)];
}

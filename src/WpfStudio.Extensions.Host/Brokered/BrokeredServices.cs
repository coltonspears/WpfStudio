using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.IO.Pipelines;
using Microsoft.ServiceHub.Framework;
using Microsoft.ServiceHub.Framework.Services;
using Microsoft.VisualStudio.Shell.ServiceBroker;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// The services that extensions offer to each other. All extensions share them.
/// </summary>
internal sealed class BrokeredServices : IBrokeredServiceContainer, IServiceBroker, IServicePromises
{
    private readonly ConcurrentDictionary<ServiceMoniker, BrokeredServiceFactory> _offers = new();
    private readonly ConcurrentDictionary<ServiceMoniker, Func<Task>> _promises = new();

    /// <inheritdoc/>
    public event EventHandler<BrokeredServicesChangedEventArgs>? AvailabilityChanged;

    /// <inheritdoc/>
    public IDisposable Proffer(ServiceRpcDescriptor serviceDescriptor, BrokeredServiceFactory factory)
    {
        var moniker = serviceDescriptor.Moniker;
        if (!_offers.TryAdd(moniker, factory))
        {
            throw new InvalidOperationException($"The service {moniker} is offered already.");
        }

        TellOf(moniker);

        return new OnDispose(() =>
        {
            _offers.TryRemove(moniker, out _);
            TellOf(moniker);
        });
    }

    /// <inheritdoc/>
    public IDisposable Proffer(ServiceRpcDescriptor serviceDescriptor, AuthorizingBrokeredServiceFactory factory) =>
        Proffer(serviceDescriptor, (moniker, options, broker, cancellationToken) => factory(moniker, options, broker, new AuthorizationServiceClient(), cancellationToken));

    /// <inheritdoc/>
    public IServiceBroker GetFullAccessServiceBroker() => this;

    /// <inheritdoc/>
    public IDisposable Promise(ServiceMoniker moniker, Func<Task> begin)
    {
        _promises[moniker] = begin;

        return new OnDispose(() => _promises.TryRemove(moniker, out _));
    }

    /// <inheritdoc/>
    public async ValueTask<T?> GetProxyAsync<T>(
        ServiceRpcDescriptor serviceDescriptor,
        ServiceActivationOptions options = default,
        CancellationToken cancellationToken = default)
        where T : class
    {
        var moniker = serviceDescriptor.Moniker;
        if (Find(_offers, moniker) is null && Find(_promises, moniker) is { } begin)
        {
            await begin().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Find(_offers, moniker) is not { } make)
        {
            return null;
        }

        options.SetClientDefaults();
        try
        {
            return await make(moniker, options, this, cancellationToken).ConfigureAwait(false) is { } service ? ServiceProxy.Of<T>(service) : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new ServiceCompositionException($"The service {moniker} couldn't be made: {error.Message}", error);
        }
    }

    /// <inheritdoc/>
    public ValueTask<IDuplexPipe?> GetPipeAsync(
        ServiceMoniker serviceMoniker,
        ServiceActivationOptions options = default,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("WpfStudio has no streams between extensions. Ask for the service itself.");

    // A service that is offered without a version answers for all of them.
    private static T? Find<T>(ConcurrentDictionary<ServiceMoniker, T> services, ServiceMoniker moniker)
        where T : class =>
        services.GetValueOrDefault(moniker) ?? services.GetValueOrDefault(new ServiceMoniker(moniker.Name));

    private void TellOf(ServiceMoniker moniker) =>
        AvailabilityChanged?.Invoke(this, new BrokeredServicesChangedEventArgs(ImmutableHashSet.Create(moniker)));
}

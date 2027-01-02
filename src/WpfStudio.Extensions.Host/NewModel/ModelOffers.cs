using Microsoft.ServiceHub.Framework;
using Microsoft.ServiceHub.Framework.Services;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Shell.ServiceBroker;
using WpfStudio.Extensions.Host.Brokered;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Offers the services of an extension to the others, also before it runs.
/// </summary>
/// <param name="container">Takes the services.</param>
/// <param name="promises">Knows of services whose extension doesn't run yet.</param>
internal sealed class ModelOffers(IBrokeredServiceContainer container, IServicePromises promises) : IDisposable
{
    private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<IDisposable> _held = [];

    /// <summary>
    /// Says which services the extension will have.
    /// </summary>
    /// <param name="services">Their names.</param>
    /// <param name="begin">Starts the extension.</param>
    public void Promise(IEnumerable<ServiceMoniker> services, Action begin) =>
        _held.AddRange(services.Select(moniker => promises.Promise(moniker, () =>
        {
            begin();

            return _settled.Task;
        })));

    /// <summary>
    /// Offers the services.
    /// </summary>
    /// <param name="activator">Makes the objects of the extension.</param>
    public void Offer(ModelActivator activator) =>
        _held.AddRange(activator.Offered.Select(service => container.Proffer(
            service.Descriptor,
            (moniker, options, _, cancellationToken) => MakeAsync(service, activator, moniker, options, cancellationToken))));

    /// <summary>
    /// Lets those go on who wait for a service, whether it came or not.
    /// </summary>
    public void Settle() => _settled.TrySetResult();

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var held in _held)
        {
            held.Dispose();
        }

        _held.Clear();
        Settle();
    }

    private static async ValueTask<object?> MakeAsync(
        ProfferedService service,
        ModelActivator activator,
        ServiceMoniker moniker,
        ServiceActivationOptions options,
        CancellationToken cancellationToken = default) =>
        service.Factory is { } make
            ? await make(moniker, options, activator.Services, new AuthorizationServiceClient(), cancellationToken)
            : activator.Make(service.Configuration.ImplementationType);
}

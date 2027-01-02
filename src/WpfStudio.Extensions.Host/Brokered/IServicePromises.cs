using Microsoft.ServiceHub.Framework;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Knows of services whose extension doesn't run yet.
/// </summary>
internal interface IServicePromises
{
    /// <summary>
    /// Says that a service can be had as soon as its extension runs.
    /// </summary>
    /// <param name="moniker">The name of the service.</param>
    /// <param name="begin">Starts the extension, and ends when it has offered its services.</param>
    /// <returns>Takes the promise back.</returns>
    IDisposable Promise(ServiceMoniker moniker, Func<Task> begin);
}

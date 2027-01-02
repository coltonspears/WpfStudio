using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;

/// <summary>
/// Gets a service of Visual Studio for a class of an extension.
/// </summary>
/// <typeparam name="TService">The service.</typeparam>
/// <typeparam name="TInterface">The interface to use of it.</typeparam>
public class AsyncServiceProviderInjection<TService, TInterface>
    where TInterface : class
{
    public async Task<TInterface> GetServiceAsync() =>
        await GetServiceAsync(assumePresent: true) ?? throw new InvalidOperationException($"There is no service {typeof(TService).Name}.");

    public async Task<TInterface> GetServiceAsync(bool assumePresent)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

        return ServiceProvider.GlobalProvider.GetService(typeof(TService)) as TInterface;
    }
}

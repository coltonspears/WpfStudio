namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The services of the IDE, without waiting.
/// </summary>
public sealed class AsyncServiceProvider : IAsyncServiceProvider
{
    public static IAsyncServiceProvider GlobalProvider { get; } = new AsyncServiceProvider();

    public System.Threading.Tasks.Task<object> GetServiceAsync(Type serviceType)
    {
        return System.Threading.Tasks.Task.FromResult(ServiceProvider.GlobalProvider.GetService(serviceType));
    }
}

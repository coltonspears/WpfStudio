namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Hands out services without waiting.
/// </summary>
public interface IAsyncServiceProvider
{
    System.Threading.Tasks.Task<object> GetServiceAsync(Type serviceType);
}

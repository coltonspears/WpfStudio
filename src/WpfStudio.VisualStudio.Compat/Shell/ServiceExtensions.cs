namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Typed ways to ask for services.
/// </summary>
public static class ServiceExtensions
{
    public static TInterface GetService<TService, TInterface>(this IServiceProvider serviceProvider)
        where TInterface : class
    {
        return GetService<TService, TInterface>(serviceProvider, true);
    }

    public static TInterface GetService<TService, TInterface>(this IServiceProvider serviceProvider, bool throwOnFailure)
        where TInterface : class
    {
        return Checked<TService, TInterface>(serviceProvider.GetService(typeof(TService)), throwOnFailure);
    }

    public static async System.Threading.Tasks.Task<TInterface> GetServiceAsync<TService, TInterface>(this IAsyncServiceProvider asyncServiceProvider)
        where TInterface : class
    {
        return await GetServiceAsync<TService, TInterface>(asyncServiceProvider, true).ConfigureAwait(true);
    }

    public static async System.Threading.Tasks.Task<TInterface> GetServiceAsync<TService, TInterface>(this IAsyncServiceProvider asyncServiceProvider, bool throwOnFailure)
        where TInterface : class
    {
        return Checked<TService, TInterface>(await asyncServiceProvider.GetServiceAsync(typeof(TService)).ConfigureAwait(true), throwOnFailure);
    }

    private static TInterface Checked<TService, TInterface>(object service, bool throwOnFailure)
        where TInterface : class
    {
        return service as TInterface ?? (throwOnFailure ? throw new ServiceUnavailableException(typeof(TService)) : null);
    }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The services of the IDE.
/// </summary>
public sealed class ServiceProvider : IServiceProvider, IDisposable
{
    private readonly IServiceProvider _source;

    public ServiceProvider(OLE.Interop.IServiceProvider sp)
        : this(sp as IServiceProvider ?? GlobalProvider)
    {
    }

    internal ServiceProvider(IServiceProvider source)
    {
        _source = source;
    }

    public static ServiceProvider GlobalProvider { get; internal set; } = new(NoServices.Instance);

    internal static IPackageHost Host { get; set; }

    internal static ISharedServices Shared { get; set; }

    public static System.Threading.Tasks.Task<object> GetGlobalServiceAsync(Type serviceType)
    {
        return AsyncServiceProvider.GlobalProvider.GetServiceAsync(serviceType);
    }

    public static System.Threading.Tasks.Task<object> GetGlobalServiceAsync(Type serviceType, bool swallowExceptions)
    {
        return GetGlobalServiceAsync(serviceType);
    }

    public static System.Threading.Tasks.Task<TInterface> GetGlobalServiceAsync<TService, TInterface>()
        where TService : class
        where TInterface : class
    {
        return GetGlobalServiceAsync<TService, TInterface>(throwOnFailure: true, default);
    }

    public static System.Threading.Tasks.Task<TInterface> GetGlobalServiceAsync<TService, TInterface>(System.Threading.CancellationToken cancellationToken)
        where TService : class
        where TInterface : class
    {
        return GetGlobalServiceAsync<TService, TInterface>(throwOnFailure: true, cancellationToken);
    }

    public static System.Threading.Tasks.Task<TInterface> GetGlobalServiceAsync<TService, TInterface>(bool throwOnFailure)
        where TService : class
        where TInterface : class
    {
        return GetGlobalServiceAsync<TService, TInterface>(throwOnFailure, default);
    }

    public static async System.Threading.Tasks.Task<TInterface> GetGlobalServiceAsync<TService, TInterface>(bool throwOnFailure, System.Threading.CancellationToken cancellationToken)
        where TService : class
        where TInterface : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var service = await GetGlobalServiceAsync(typeof(TService)).ConfigureAwait(false) as TInterface;

        return service is null && throwOnFailure ? throw new ServiceUnavailableException(typeof(TService)) : service;
    }

    public object GetService(Type serviceType)
    {
        return _source.GetService(serviceType);
    }

    public void Dispose()
    {
    }
}

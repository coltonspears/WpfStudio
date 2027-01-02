using System.Globalization;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.ServiceHub.Framework;
using Microsoft.ServiceHub.Framework.Services;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// An extension.
/// </summary>
public abstract class ExtensionCore : IDisposable
{
    private readonly CancellationTokenSource _shutdown = new();

    [CompileTimeEvaluation]
    public abstract ExtensionConfiguration ExtensionConfiguration { get; }

    public Version ExtensionAssemblyVersion => GetType().Assembly.GetName().Version;

    public CancellationToken ShutdownToken => _shutdown.Token;

    public IServiceProvider ServiceProvider { get; internal set; }

    protected virtual ResourceManager ResourceManager => null;

    public void Dispose()
    {
        _shutdown.Cancel();
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    internal void Configure(IServiceCollection services) => InitializeServices(services);

    internal Task StartAsync(VisualStudioExtensibility extensibility, CancellationToken cancellationToken) => OnInitializedAsync(extensibility, cancellationToken);

    internal string FindText(string name) => ResourceManager?.GetString(name, CultureInfo.CurrentUICulture);

    protected virtual void InitializeServices(IServiceCollection serviceCollection)
    {
    }

    protected virtual Task OnInitializedAsync(VisualStudioExtensibility extensibility, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual void Dispose(bool disposing)
    {
    }

    /// <summary>
    /// Makes a service that the extension offers.
    /// </summary>
    public delegate Task<object> ProfferedServiceFactory(
        ServiceMoniker moniker,
        ServiceActivationOptions options,
        IServiceProvider serviceProvider,
        AuthorizationServiceClient authorizationServiceClient,
        CancellationToken cancellationToken);
}

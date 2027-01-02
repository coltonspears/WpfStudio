using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Makes the objects of an extension and gives them what their constructors ask for.
/// </summary>
internal sealed class ModelActivator : IDisposable
{
    private readonly ExtensionCore _extension;
    private readonly VisualStudioExtensibility _extensibility;
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;

    /// <summary>
    /// Asks the extension for its services.
    /// </summary>
    /// <param name="extension">The extension.</param>
    /// <param name="extensibility">What it can use of WpfStudio.</param>
    /// <param name="name">Its name.</param>
    public ModelActivator(ExtensionCore extension, VisualStudioExtensibility extensibility, string name)
    {
        _extension = extension;
        _extensibility = extensibility;
        var services = new ServiceCollection();
        services.AddSingleton(extensibility);
        for (var type = extension.GetType(); type is not null && type.IsAssignableTo(typeof(ExtensionCore)); type = type.BaseType)
        {
            // Its parts ask for it by its own class, or by one that it builds on.
            services.AddSingleton(type, extension);
        }

        services.AddSingleton(new TraceSource(name));
        services.AddTransient(typeof(MefInjection<>));
        services.AddTransient(typeof(MefInjection<,>));
        services.AddTransient(typeof(AsyncServiceProviderInjection<,>));
        extension.Configure(services);
        _services = services.BuildServiceProvider();

        // Extensions register what uses Visual Studio as scoped, and all of their objects share it.
        _scope = _services.CreateScope();
        extension.ServiceProvider = _scope.ServiceProvider;
    }

    /// <summary>
    /// The extension's own services.
    /// </summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    /// <summary>
    /// The services that it offers to other extensions.
    /// </summary>
    public IEnumerable<ProfferedService> Offered => Services.GetServices<ProfferedService>();

    /// <summary>
    /// Makes an object.
    /// </summary>
    /// <param name="type">Its class.</param>
    public object Make(Type type)
    {
        using var creation = new Creation(_extension, _extensibility);

        return ActivatorUtilities.GetServiceOrCreateInstance(_scope.ServiceProvider, type);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
    }
}

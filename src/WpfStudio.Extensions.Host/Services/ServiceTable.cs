using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Hands extensions the services they ask for: WpfStudio's own and those that extensions offer each other.
/// </summary>
public sealed class ServiceTable : System.IServiceProvider, ISharedServices
{
    private readonly ConcurrentDictionary<string, Lazy<object>> _services = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, string> _keys = [];
    private readonly ConcurrentDictionary<string, bool> _missing = new(StringComparer.Ordinal);
    private readonly IMessenger _messenger;

    /// <summary>
    /// Fills the table. No service is made yet.
    /// </summary>
    /// <param name="sources">Bring WpfStudio's own services.</param>
    /// <param name="messenger">Tells when an extension asks for something that isn't there.</param>
    public ServiceTable(IEnumerable<IServiceSource> sources, IMessenger messenger)
    {
        _messenger = messenger;
        foreach (var service in sources.SelectMany(source => source.Services))
        {
            var made = new Lazy<object>(service.Create);
            foreach (var name in service.Names)
            {
                Keep(name, made);
            }
        }
    }

    /// <summary>
    /// The services that were asked for and aren't there.
    /// </summary>
    public IReadOnlyCollection<string> Missing => [.. _missing.Keys.Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public object? GetService(Type serviceType)
    {
        if (_services.TryGetValue(KeyOf(serviceType), out var service) || (IdOf(serviceType) is { } id && _keys.TryGetValue(id, out var key) && _services.TryGetValue(key, out service)))
        {
            return service.Value;
        }

        // Controls of .NET ask for services of a designer everywhere and go on without them.
        var isOfVisualStudio = serviceType.Namespace?.StartsWith("System", StringComparison.Ordinal) != true;
        if (isOfVisualStudio && _missing.TryAdd(KeyOf(serviceType), true))
        {
            _messenger.Send(new ServiceMissingMessage(KeyOf(serviceType)));
        }

        return null;
    }

    void ISharedServices.Add(Type serviceType, Func<object> create) => Keep(serviceType, new Lazy<object>(create));

    void ISharedServices.Remove(Type serviceType) => _services.TryRemove(KeyOf(serviceType), out _);

    // By name, because an extension may carry its own copy of the type that names a service.
    private static string KeyOf(Type type) => type.FullName ?? type.Name;

    // Some declare a type of their own that has nothing but the id in common with the one of Visual Studio.
    private static Guid? IdOf(Type type) => type.IsDefined(typeof(GuidAttribute), inherit: false) ? type.GUID : null;

    private void Keep(Type name, Lazy<object> service)
    {
        _services[KeyOf(name)] = service;
        if (IdOf(name) is { } id)
        {
            _keys[id] = KeyOf(name);
        }
    }
}

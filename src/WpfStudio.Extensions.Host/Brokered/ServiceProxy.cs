using System.Collections.Concurrent;
using System.Reflection;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Shows a service as the interface that somebody else has for it. Each side is built with its own copy of the interface, and in
/// Visual Studio only names and values pass between them. So members are found by name here, and values are copied from one side's
/// classes to the other's.
/// </summary>
internal class ServiceProxy : DispatchProxy, IDisposable
{
    private static readonly ConcurrentDictionary<Lookup, ServiceCall> Calls = new();

    private object _service = new();

    /// <summary>
    /// Shows a service as an interface. One that has the interface itself is given as it is.
    /// </summary>
    /// <typeparam name="T">The interface.</typeparam>
    /// <param name="service">The service.</param>
    public static T Of<T>(object service)
        where T : class
    {
        if (service is T same)
        {
            return same;
        }

        var shown = Create<T, ServiceProxy>();
        if (shown is ServiceProxy proxy)
        {
            proxy._service = service;
        }

        return shown;
    }

    /// <inheritdoc/>
    public void Dispose() => (_service as IDisposable)?.Dispose();

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.DeclaringType == typeof(IDisposable))
        {
            Dispose();

            return null;
        }

        return Calls
            .GetOrAdd(new Lookup(_service.GetType(), targetMethod), lookup => ServiceCall.Find(lookup.Service, lookup.Asked))
            .Run(_service, args ?? []);
    }

    private sealed record Lookup(Type Service, MethodInfo Asked);
}

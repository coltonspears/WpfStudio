using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Says which services a library has. Visual Studio's build tools write it, so that a service can be found before its extension runs.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ServiceFactoryRegistrationAttribute(
    string serviceName,
    string serviceVersion,
    Type factoryType,
    Type instanceType = null,
    Type interfaceType = null) : Attribute
{
    public ServiceMoniker Moniker { get; } = new(serviceName, Version.TryParse(serviceVersion, out var version) ? version : null);

    public Type FactoryType { get; } = factoryType;

    public Type InstanceType { get; } = instanceType;

    public Type InterfaceType { get; } = interfaceType;
}

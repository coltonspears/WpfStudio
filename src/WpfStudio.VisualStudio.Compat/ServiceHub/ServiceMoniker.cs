using System.ComponentModel;
using Newtonsoft.Json;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// The name of a service that one extension offers to others, and its version.
/// </summary>
[TypeConverter(typeof(ServiceMonikerConverter))]
[JsonObject]
public class ServiceMoniker : IEquatable<ServiceMoniker>
{
    public ServiceMoniker(string name)
        : this(name, version: null)
    {
    }

    [JsonConstructor]
    public ServiceMoniker(string name, Version version)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
        Version = version;
    }

    public string Name { get; }

    public Version Version { get; }

    public static bool operator ==(ServiceMoniker left, ServiceMoniker right) => Equals(left, right);

    public static bool operator !=(ServiceMoniker left, ServiceMoniker right) => !Equals(left, right);

    public bool Equals(ServiceMoniker other) => other is not null && Name == other.Name && Equals(Version, other.Version);

    /// <inheritdoc/>
    public override bool Equals(object obj) => Equals(obj as ServiceMoniker);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Name, Version);

    /// <inheritdoc/>
    public override string ToString() => Version is null ? Name : $"{Name} ({Version})";
}

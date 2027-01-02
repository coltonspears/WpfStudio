namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Describes a service that an extension offers to others.
/// </summary>
[CompileTimeEvaluation]
public sealed class BrokeredServiceConfiguration(string serviceName, Version version, Type implementationType) :
    IEquatable<BrokeredServiceConfiguration>,
    IVisualStudioContributionProperty
{
    public string Name { get; } = serviceName;

    public Version Version { get; } = version;

    public Type ImplementationType { get; } = implementationType;

    public BrokeredServiceAudience ServiceAudience { get; init; } = BrokeredServiceAudience.Local;

    public Type[] AdditionalServiceInterfaceTypes { get; init; }

    public bool Equals(BrokeredServiceConfiguration other) =>
        other is not null
        && Name == other.Name
        && Equals(Version, other.Version)
        && ImplementationType == other.ImplementationType
        && ServiceAudience == other.ServiceAudience;

    /// <inheritdoc/>
    public override bool Equals(object obj) => Equals(obj as BrokeredServiceConfiguration);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Name, Version, ImplementationType, ServiceAudience);
}

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What an extension says about itself.
/// </summary>
public sealed record ExtensionConfiguration
{
    public ExtensionMetadata Metadata { get; init; }

    public bool RequiresInProcessHosting { get; init; }

    public ActivationConstraint LoadedWhen { get; init; }
}

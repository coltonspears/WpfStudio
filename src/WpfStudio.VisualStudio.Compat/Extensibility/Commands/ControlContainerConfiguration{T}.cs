namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What an extension says about a menu or a toolbar.
/// </summary>
/// <typeparam name="T">What it can hold.</typeparam>
public abstract record ControlContainerConfiguration<T> : ControlContainerConfiguration
    where T : ContainerChild
{
    protected ControlContainerConfiguration(string displayName)
        : base(displayName)
    {
    }

    public T[] Children { get; init; }

    internal override IReadOnlyList<ContainerChild> Items => Children ?? [];
}

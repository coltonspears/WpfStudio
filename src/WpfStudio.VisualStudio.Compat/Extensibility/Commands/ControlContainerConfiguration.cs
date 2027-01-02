namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What an extension says about a menu or a toolbar.
/// </summary>
public abstract record ControlContainerConfiguration : IVisualStudioContributionProperty
{
    protected ControlContainerConfiguration(string displayName)
    {
        DisplayName = displayName;
    }

    public string DisplayName { get; }

    public CommandPlacement[] Placements { get; init; }

    public string TooltipText { get; init; }

    internal abstract IReadOnlyList<ContainerChild> Items { get; }
}

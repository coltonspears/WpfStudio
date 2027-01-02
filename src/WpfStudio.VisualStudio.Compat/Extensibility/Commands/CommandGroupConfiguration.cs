namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Commands that belong together.
/// </summary>
public sealed record CommandGroupConfiguration : IVisualStudioContributionProperty
{
    public CommandGroupConfiguration()
        : this([])
    {
    }

    public CommandGroupConfiguration(params GroupPlacement[] placements)
    {
        Placements = placements;
    }

    public GroupPlacement[] Placements { get; }

    public GroupChild[] Children { get; init; }
}

namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Everything one extension adds to the IDE before any of its code runs.
/// </summary>
public sealed record ContributionSet
{
    /// <summary>
    /// Its commands.
    /// </summary>
    public IReadOnlyList<ContributedCommand> Commands { get; init; } = [];

    /// <summary>
    /// Where its commands and menus go.
    /// </summary>
    public IReadOnlyList<MenuPlacement> Placements { get; init; } = [];

    /// <summary>
    /// Its panes.
    /// </summary>
    public IReadOnlyList<ContributedPane> Panes { get; init; } = [];

    /// <summary>
    /// Its pages of settings.
    /// </summary>
    public IReadOnlyList<ContributedOptionsPage> OptionsPages { get; init; } = [];
}

namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Everything that was added to the IDE at run time. Used on the UI thread only.
/// </summary>
public interface IContributionRegistry
{
    /// <summary>
    /// Every added command.
    /// </summary>
    IReadOnlyCollection<ContributedCommand> Commands { get; }

    /// <summary>
    /// Every added pane.
    /// </summary>
    IReadOnlyCollection<ContributedPane> Panes { get; }

    /// <summary>
    /// Every added page of settings.
    /// </summary>
    IReadOnlyCollection<ContributedOptionsPage> OptionsPages { get; }

    /// <summary>
    /// Adds a set. Disposing the result takes it out again.
    /// </summary>
    IDisposable Add(ContributionSet set);

    /// <summary>
    /// The command with an id, or null.
    /// </summary>
    ContributedCommand? FindCommand(string id);

    /// <summary>
    /// The pane with an id, or null.
    /// </summary>
    ContributedPane? FindPane(string id);

    /// <summary>
    /// What to show at a place now, with every command's state brought up to date.
    /// </summary>
    IReadOnlyList<MenuNode> MenuAt(string place);
}

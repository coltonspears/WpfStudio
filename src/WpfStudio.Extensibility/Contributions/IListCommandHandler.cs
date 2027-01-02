namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// The handler of a command that stands for a list, such as recent files, and shows one menu item for each entry.
/// </summary>
public interface IListCommandHandler : ICommandHandler
{
    /// <summary>
    /// The entries to show now.
    /// </summary>
    IReadOnlyList<ContributedCommand> Expand(ContributedCommand command);
}

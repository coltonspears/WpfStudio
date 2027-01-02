namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A command in a menu.
/// </summary>
/// <param name="Command">The command.</param>
public sealed record CommandNode(ContributedCommand Command) : MenuNode;

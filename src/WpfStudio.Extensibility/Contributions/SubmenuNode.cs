namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A menu in a menu.
/// </summary>
/// <param name="Menu">The menu.</param>
/// <param name="Items">What it holds.</param>
public sealed record SubmenuNode(ContributedMenu Menu, IReadOnlyList<MenuNode> Items) : MenuNode;

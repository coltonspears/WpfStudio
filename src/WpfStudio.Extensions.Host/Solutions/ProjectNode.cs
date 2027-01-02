namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// A node of a project's tree.
/// </summary>
/// <param name="Id">The number that extensions know it by. It stays the same while the node exists.</param>
/// <param name="Path">The file or folder.</param>
/// <param name="Name">What the tree shows.</param>
/// <param name="Kind">What it is.</param>
/// <param name="BuildAction">What a build does with the file. Empty for a folder.</param>
internal sealed record ProjectNode(uint Id, string Path, string Name, ItemKind Kind, string BuildAction)
{
    /// <summary>
    /// The node above. Null for the project itself.
    /// </summary>
    public ProjectNode? Parent { get; init; }

    /// <summary>
    /// The nodes below, folders first.
    /// </summary>
    public List<ProjectNode> Children { get; } = [];

    /// <summary>
    /// The node after this one in the same folder, or null.
    /// </summary>
    public ProjectNode? Next => Parent is { } parent ? parent.Children.ElementAtOrDefault(parent.Children.IndexOf(this) + 1) : null;
}

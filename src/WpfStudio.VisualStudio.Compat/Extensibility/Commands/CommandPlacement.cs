namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Where a command goes.
/// </summary>
public sealed record CommandPlacement
{
    internal CommandPlacement(string place)
    {
        Place = place;
    }

    public ushort Priority { get; private init; }

    /// <summary>
    /// The menu of WpfStudio, or empty when the place is a group of Visual Studio's.
    /// </summary>
    internal string Place { get; } = "";

    internal Guid Set { get; private init; }

    internal uint Id { get; private init; }

    /// <summary>
    /// A group of a menu of Visual Studio.
    /// </summary>
    /// <param name="guid">The set that the group is in.</param>
    /// <param name="id">The group.</param>
    /// <param name="priority">Its order among the others there.</param>
    public static CommandPlacement VsctParent(Guid guid, uint id, ushort priority) => new("") { Set = guid, Id = id, Priority = priority };

    public CommandPlacement WithPriority(ushort priority) => this with { Priority = priority };

    /// <summary>
    /// Places that are always there.
    /// </summary>
    public static class KnownPlacements
    {
        public static CommandPlacement ToolsMenu => new("Tools");

        public static CommandPlacement ExtensionsMenu => new("Extensions");

        public static CommandPlacement ViewOtherWindowsMenu => new("View");
    }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The names of the ways in which the items of a tree belong together.
/// </summary>
public static class KnownRelationships
{
    /// <summary>
    /// What is below an item.
    /// </summary>
    public const string Contains = "Contains";

    /// <summary>
    /// What an item is below.
    /// </summary>
    public const string ContainedBy = "ContainedBy";
}

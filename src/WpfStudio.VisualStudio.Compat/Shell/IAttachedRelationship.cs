namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// How added items belong to the item above them.
/// </summary>
public interface IAttachedRelationship
{
    string Name { get; }

    string DisplayName { get; }
}

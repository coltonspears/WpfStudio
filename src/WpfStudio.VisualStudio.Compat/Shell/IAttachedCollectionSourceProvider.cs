namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds items below those of the Solution Explorer.
/// </summary>
public interface IAttachedCollectionSourceProvider
{
    IEnumerable<IAttachedRelationship> GetRelationships(object item);

    IAttachedCollectionSource CreateCollectionSource(object item, string relationshipName);
}

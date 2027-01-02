namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Takes part in the search of the Solution Explorer.
/// </summary>
public interface ISearchProvider
{
    void Search(IRelationshipSearchParameters parameters, Action<ISearchResult> resultAccumulator);
}

namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Something that a search found.
/// </summary>
public interface ISearchResult
{
    object GetDisplayItem();
}

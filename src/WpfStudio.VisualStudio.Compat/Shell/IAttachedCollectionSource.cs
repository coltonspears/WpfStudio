namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The items that an extension hangs below an item of the Solution Explorer.
/// </summary>
public interface IAttachedCollectionSource
{
    object SourceItem { get; }

    bool HasItems { get; }

    System.Collections.IEnumerable Items { get; }
}

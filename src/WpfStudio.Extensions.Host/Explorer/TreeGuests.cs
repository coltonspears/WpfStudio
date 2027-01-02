using System.ComponentModel.Composition;
using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensions.Host.Editing.Parts;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// The parts of extensions that want to have something to do with Solution Explorer.
/// </summary>
[Export]
internal sealed class TreeGuests
{
    /// <summary>
    /// Hang entries below the rows of the tree, and below each other's.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IAttachedCollectionSourceProvider, PartInfo>> Providers { get; init; }

    /// <summary>
    /// Take part in its search.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ISearchProvider, PartInfo>> Searches { get; init; }
}

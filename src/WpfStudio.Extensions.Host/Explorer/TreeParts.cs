using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using WpfStudio.Extensions.Host.Composition;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Collects what extensions have for Solution Explorer.
/// </summary>
internal sealed class TreeParts : IPartSource
{
    /// <inheritdoc/>
    public IEnumerable<ComposablePartCatalog> Catalogs => [new TypeCatalog(typeof(TreeGuests))];

    /// <inheritdoc/>
    public void Add(CompositionBatch batch)
    {
    }
}

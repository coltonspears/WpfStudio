using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;

namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// Parts of WpfStudio that those of extensions can import.
/// </summary>
internal interface IPartSource
{
    /// <summary>
    /// Classes that are made when they are first imported.
    /// </summary>
    IEnumerable<ComposablePartCatalog> Catalogs { get; }

    /// <summary>
    /// Adds objects that exist already.
    /// </summary>
    /// <param name="batch">Takes them.</param>
    void Add(CompositionBatch batch);
}

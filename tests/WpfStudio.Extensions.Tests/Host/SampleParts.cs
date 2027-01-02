using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using WpfStudio.Extensions.Host.Composition;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Parts of a test, as if an extension had them.
/// </summary>
/// <param name="parts">The parts.</param>
internal sealed class SampleParts(IReadOnlyList<Type> parts) : IPartSource
{
    /// <inheritdoc/>
    public IEnumerable<ComposablePartCatalog> Catalogs => [new TypeCatalog(parts)];

    /// <inheritdoc/>
    public void Add(CompositionBatch batch)
    {
        // The catalog has them all.
    }
}

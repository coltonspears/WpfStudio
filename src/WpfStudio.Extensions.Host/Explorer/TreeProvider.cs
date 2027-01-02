using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// A part of an extension that hangs entries into the tree.
/// </summary>
/// <param name="Part">The part.</param>
/// <param name="Place">Where its entries stand among those of the tree itself.</param>
/// <param name="Contexts">The states that the window has to be in, of which one is enough. Without any it always takes part.</param>
internal sealed record TreeProvider(IAttachedCollectionSourceProvider Part, EntryPlace Place, IReadOnlyList<UIContext> Contexts)
{
    /// <summary>
    /// Whether it takes part now.
    /// </summary>
    public bool IsActive => Contexts.Count == 0 || Contexts.Any(context => context.IsActive);
}

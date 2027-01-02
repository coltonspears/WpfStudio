namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Drags items.
/// </summary>
public interface IDragDropSourceController
{
    bool DoDragDrop(IEnumerable<object> items);
}

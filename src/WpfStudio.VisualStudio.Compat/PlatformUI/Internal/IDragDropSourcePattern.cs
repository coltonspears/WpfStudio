namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that can be dragged.
/// </summary>
public interface IDragDropSourcePattern
{
    IDragDropSourceController DragDropSourceController { get; }
}

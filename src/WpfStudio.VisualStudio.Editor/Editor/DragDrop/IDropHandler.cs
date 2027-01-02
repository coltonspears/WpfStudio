namespace Microsoft.VisualStudio.Text.Editor.DragDrop;

/// <summary>
/// Handles what is dropped on an editor.
/// </summary>
public interface IDropHandler
{
    /// <summary>
    /// Something comes over the editor.
    /// </summary>
    DragDropPointerEffects HandleDragStarted(DragDropInfo dragDropInfo);

    /// <summary>
    /// Something moves over the editor.
    /// </summary>
    DragDropPointerEffects HandleDraggingOver(DragDropInfo dragDropInfo);

    /// <summary>
    /// Something was dropped.
    /// </summary>
    DragDropPointerEffects HandleDataDropped(DragDropInfo dragDropInfo);

    /// <summary>
    /// This can be dropped here.
    /// </summary>
    bool IsDropEnabled(DragDropInfo dragDropInfo);

    /// <summary>
    /// Dragging was given up.
    /// </summary>
    void HandleDragCanceled();
}

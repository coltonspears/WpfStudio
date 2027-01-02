namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that something can be dropped on.
/// </summary>
public interface IDragDropTargetPattern
{
    DirectionalDropArea SupportedAreas { get; }

    void OnDragEnter(DirectionalDropArea dropArea, System.Windows.DragEventArgs e);

    void OnDragOver(DirectionalDropArea dropArea, System.Windows.DragEventArgs e);

    void OnDragLeave(DirectionalDropArea dropArea, System.Windows.DragEventArgs e);

    void OnDrop(DirectionalDropArea dropArea, System.Windows.DragEventArgs e);
}

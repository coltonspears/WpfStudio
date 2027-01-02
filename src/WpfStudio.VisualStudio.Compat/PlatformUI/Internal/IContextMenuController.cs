namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Opens the menu of items.
/// </summary>
public interface IContextMenuController
{
    bool ShowContextMenu(IEnumerable<object> items, System.Windows.Point location);
}

namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that has a menu.
/// </summary>
public interface IContextMenuPattern
{
    IContextMenuController ContextMenuController { get; }
}

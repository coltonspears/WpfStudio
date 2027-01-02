using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// A window of the IDE.
/// </summary>
public interface Window2 : Window
{
    new EnvDTE.Windows Collection { get; }

    new bool Visible { get; set; }

    new int Left { get; set; }

    new int Top { get; set; }

    new int Width { get; set; }

    new int Height { get; set; }

    new vsWindowState WindowState { get; set; }

    new vsWindowType Type { get; }

    new int HWnd { get; }

    new string Kind { get; }

    new string ObjectKind { get; }

    new object Object { get; }

    new ProjectItem ProjectItem { get; }

    new Project Project { get; }

    new DTE DTE { get; }

    new Document Document { get; }

    new object Selection { get; }

    new bool Linkable { get; set; }

    new string Caption { get; set; }

    new bool IsFloating { get; set; }

    new bool AutoHides { get; set; }

    new void SetFocus();

    new void Detach();

    new void Activate();

    new void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo);

    object CommandBars { get; }
}

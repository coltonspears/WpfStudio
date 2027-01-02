namespace EnvDTE;

/// <summary>
/// A window of the IDE.
/// </summary>
public interface Window
{
    Windows Collection { get; }

    bool Visible { get; set; }

    int Left { get; set; }

    int Top { get; set; }

    int Width { get; set; }

    int Height { get; set; }

    vsWindowState WindowState { get; set; }

    vsWindowType Type { get; }

    int HWnd { get; }

    string Kind { get; }

    string ObjectKind { get; }

    object Object { get; }

    ProjectItem ProjectItem { get; }

    Project Project { get; }

    DTE DTE { get; }

    Document Document { get; }

    object Selection { get; }

    bool Linkable { get; set; }

    string Caption { get; set; }

    bool IsFloating { get; set; }

    bool AutoHides { get; set; }

    void SetFocus();

    void Detach();

    void Activate();

    void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo);
}

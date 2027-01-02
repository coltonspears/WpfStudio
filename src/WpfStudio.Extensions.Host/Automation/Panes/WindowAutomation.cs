using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// A window in the automation model. Where it is and how large is the user's affair in WpfStudio, so those members do nothing.
/// </summary>
/// <param name="automation">The model.</param>
internal abstract class WindowAutomation(IAutomation automation) : AutomationObject(automation)
{
    public abstract string Caption { get; }

    public abstract string Kind { get; }

    public abstract vsWindowType Type { get; }

    public virtual string ObjectKind => "";

    public virtual object? Object => null;

    public virtual Document? Document => null;

    public virtual ProjectItem? ProjectItem => null;

    public virtual object? Selection => null;

    public virtual int HWnd => 0;

    public virtual bool Visible { get; set; } = true;

    public Project? Project => ProjectItem?.ContainingProject;

    public EnvDTE.Windows Collection => DTE.Windows;

    public int Left { get; set; }

    public int Top { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public bool IsFloating { get; set; }

    public bool AutoHides { get; set; }

    public bool Linkable { get; set; }

    public vsWindowState WindowState { get; set; }

    public abstract void Activate();

    public void SetFocus() => Activate();

    public abstract void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo);
}

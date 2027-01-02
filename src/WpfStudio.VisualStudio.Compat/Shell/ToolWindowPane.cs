using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A window that docks.
/// </summary>
public class ToolWindowPane : WindowPane
{
    private string _caption;

    public ToolWindowPane()
    {
    }

    public ToolWindowPane(IServiceProvider provider)
        : base(provider)
    {
    }

    public object Frame { get; set; }

    public object Package
    {
        get => Owner;
        set
        {
        }
    }

    public string Caption
    {
        get => _caption;
        set
        {
            _caption = value;
            (Frame as IVsWindowFrame)?.SetProperty((int)__VSFPROPID.VSFPROPID_Caption, value);
        }
    }

    public Imaging.Interop.ImageMoniker BitmapImageMoniker { get; set; }

    public int BitmapResourceID { get; set; }

    public int BitmapIndex { get; set; }

    [Support(ApiSupport.Partial, "The toolbar shows above the content, and only when the window's constructor sets it.")]
    public CommandID ToolBar { get; set; }

    public int ToolBarLocation { get; set; }

    public OLE.Interop.IOleCommandTarget ToolBarCommandTarget { get; set; }

    [Support(ApiSupport.Unsupported, "An extension's window has no search box.")]
    public virtual bool SearchEnabled => false;

    public virtual void OnToolWindowCreated()
    {
    }

    public virtual void OnToolBarAdded()
    {
    }

    public virtual object GetIVsWindowPane()
    {
        return this;
    }

    internal override void Connect(Package package, int id)
    {
        base.Connect(package, id);
        Frame = ServiceProvider.Host?.FrameFor(package, this, id);
        OnToolWindowCreated();
        if (ToolBar is not null)
        {
            OnToolBarAdded();
        }
    }
}

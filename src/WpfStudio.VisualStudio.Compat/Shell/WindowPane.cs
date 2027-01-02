using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The content of a window.
/// </summary>
public abstract class WindowPane : IVsWindowPane, OLE.Interop.IOleCommandTarget, IServiceProvider, IDisposable
{
    private readonly IServiceProvider _services;
    private bool _created;
    private bool _disposed;

    protected WindowPane()
        : this(null)
    {
    }

    protected WindowPane(IServiceProvider provider)
    {
        _services = provider;
    }

    public virtual object Content { get; set; }

    public virtual System.Windows.Forms.IWin32Window Window => null;

    internal Package Owner { get; private set; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    object IServiceProvider.GetService(Type serviceType)
    {
        return GetService(serviceType);
    }

    int OLE.Interop.IOleCommandTarget.QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLE.Interop.OLECMD[] prgCmds, IntPtr pCmdText)
    {
        return (int)OLE.Interop.Constants.OLECMDERR_E_UNKNOWNGROUP;
    }

    int OLE.Interop.IOleCommandTarget.Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
    {
        return (int)OLE.Interop.Constants.OLECMDERR_E_UNKNOWNGROUP;
    }

    int IVsWindowPane.SetSite(OLE.Interop.IServiceProvider psp)
    {
        return VSConstants.S_OK;
    }

    int IVsWindowPane.CreatePaneWindow(IntPtr hwndParent, int x, int y, int cx, int cy, out IntPtr hwnd)
    {
        hwnd = IntPtr.Zero;
        return VSConstants.E_NOTIMPL;
    }

    int IVsWindowPane.GetDefaultSize(OLE.Interop.SIZE[] pSize)
    {
        return VSConstants.E_NOTIMPL;
    }

    int IVsWindowPane.ClosePane()
    {
        Dispose();
        return VSConstants.S_OK;
    }

    int IVsWindowPane.LoadViewState(object pStream)
    {
        return VSConstants.S_OK;
    }

    int IVsWindowPane.SaveViewState(object pStream)
    {
        return VSConstants.S_OK;
    }

    int IVsWindowPane.TranslateAccelerator(OLE.Interop.MSG[] lpmsg)
    {
        return VSConstants.S_FALSE;
    }

    internal virtual void Connect(Package package, int id)
    {
        Owner = package;
        if (_created)
        {
            return;
        }

        _created = true;
        Initialize();
        OnCreate();
    }

    internal void CloseCore()
    {
        OnClose();
    }

    protected virtual void Initialize()
    {
    }

    protected virtual void OnCreate()
    {
    }

    protected virtual void OnClose()
    {
        Dispose();
    }

    protected virtual bool PreProcessMessage(ref System.Windows.Forms.Message m)
    {
        return false;
    }

    protected virtual object GetService(Type serviceType)
    {
        return (Owner as IServiceProvider ?? _services ?? ServiceProvider.GlobalProvider).GetService(serviceType);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing && Content is IDisposable content)
        {
            content.Dispose();
        }
    }
}

using Microsoft.VisualStudio.OLE.Interop;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The content of a window frame.
/// </summary>
public interface IVsWindowPane
{
    int SetSite(OLE.Interop.IServiceProvider psp);

    int CreatePaneWindow(IntPtr hwndParent, int x, int y, int cx, int cy, out IntPtr hwnd);

    int GetDefaultSize(SIZE[] pSize);

    int ClosePane();

    int LoadViewState(object pStream);

    int SaveViewState(object pStream);

    int TranslateAccelerator(MSG[] lpmsg);
}

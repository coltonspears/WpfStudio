using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// The frame around one window of an extension.
/// </summary>
/// <param name="panes">The panes of WpfStudio's window.</param>
/// <param name="pane">The window.</param>
/// <param name="id">The window's id in WpfStudio.</param>
internal sealed class WindowFrame(IIdePanes panes, WindowPane pane, string id) : IVsWindowFrame, IVsWindowFrame2, IVsWindowFrame4
{
    private readonly Registrations<IVsWindowFrameNotify> _listeners = new();
    private readonly Dictionary<int, object?> _properties = [];

    /// <inheritdoc/>
    public int Show()
    {
        panes.Show(id);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ShowNoActivate() => Show();

    /// <inheritdoc/>
    public int Hide()
    {
        panes.Close(id);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsVisible() => panes.IsShown(id) ? VSConstants.S_OK : VSConstants.S_FALSE;

    /// <inheritdoc/>
    public int IsOnScreen(out int pfOnScreen)
    {
        pfOnScreen = panes.IsShown(id) ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int CloseFrame(uint grfSaveOptions) => Hide();

    /// <inheritdoc/>
    public int SetFramePos(VSSETFRAMEPOS dwSFP, ref Guid rguidRelativeTo, int x, int y, int cx, int cy) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetFramePos(VSSETFRAMEPOS[] pdwSFP, out Guid pguidRelativeTo, out int px, out int py, out int pcx, out int pcy)
    {
        pguidRelativeTo = Guid.Empty;
        (px, py, pcx, pcy) = (0, 0, 0, 0);

        return VSConstants.E_NOTIMPL;
    }

    /// <inheritdoc/>
    public int GetProperty(int propid, out object? pvar)
    {
        pvar = (__VSFPROPID)propid switch
        {
            __VSFPROPID.VSFPROPID_DocView       => pane,
            __VSFPROPID.VSFPROPID_Caption       => (pane as ToolWindowPane)?.Caption ?? "",
            __VSFPROPID.VSFPROPID_FrameMode     => VSFRAMEMODE.VSFM_Dock,
            _                                   => _properties.GetValueOrDefault(propid)
        };

        return pvar is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetProperty(int propid, object? var)
    {
        switch ((__VSFPROPID)propid)
        {
            case __VSFPROPID.VSFPROPID_Caption:
                panes.SetTitle(id, var as string ?? "");
                break;
            case __VSFPROPID.VSFPROPID_ViewHelper when var is IVsWindowFrameNotify listener:
                _listeners.Add(listener, out _);
                break;
            default:
                _properties[propid] = var;
                break;
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetGuidProperty(int propid, out Guid pguid)
    {
        pguid = propid == (int)__VSFPROPID.VSFPROPID_GuidPersistenceSlot ? pane.GetType().GUID : Guid.Empty;

        return pguid == Guid.Empty ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetGuidProperty(int propid, ref Guid rguid) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int QueryViewInterface(ref Guid riid, out nint ppv)
    {
        ppv = 0;

        return VSConstants.E_NOINTERFACE;
    }

    /// <inheritdoc/>
    public int Advise(IVsWindowFrameNotify pNotify, out uint pdwCookie) => _listeners.Add(pNotify, out pdwCookie);

    /// <inheritdoc/>
    public int Unadvise(uint dwCookie) => _listeners.Remove(dwCookie);

    /// <inheritdoc/>
    public int ActivateOwnerDockedWindow() => Show();

    /// <inheritdoc/>
    public bool GetWindowScreenRect(out int screenLeft, out int screenTop, out int screenWidth, out int screenHeight)
    {
        var place = ScreenPlace.Of(pane.Content);
        (screenLeft, screenTop, screenWidth, screenHeight) = place ?? new ScreenPlace(0, 0, 0, 0);

        return place is not null;
    }

    /// <summary>
    /// Tells the extension that the user can see the window now, or no longer.
    /// </summary>
    /// <param name="isShown">Whether it can be seen.</param>
    public void OnShown(bool isShown)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnShow((int)(isShown ? __FRAMESHOW.FRAMESHOW_WinShown : __FRAMESHOW.FRAMESHOW_WinHidden));
        }
    }
}

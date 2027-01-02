using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The tab of an open file.
/// </summary>
/// <param name="cookie">The file's number in the running document table.</param>
/// <param name="window">The tab's editors and their text.</param>
/// <param name="documents">Shows and closes it.</param>
/// <param name="projects">The projects it may belong to.</param>
internal sealed class DocumentFrame(uint cookie, CodeWindow window, IIdeDocuments documents, IOpenProjects projects) : IVsWindowFrame, IVsWindowFrame2, IVsWindowFrame4
{
    private readonly Registrations<IVsWindowFrameNotify> _listeners = new();
    private readonly Dictionary<int, object?> _properties = [];

    /// <summary>
    /// The document.
    /// </summary>
    public IIdeDocument Document => window.Data.Document;

    /// <inheritdoc/>
    public int Show()
    {
        UiWait.For(() => documents.OpenAsync(Document.Path));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ShowNoActivate() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int Hide() => CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_PromptSave);

    /// <inheritdoc/>
    public int IsVisible() => documents.Find(Document.Path) is null ? VSConstants.S_FALSE : VSConstants.S_OK;

    /// <inheritdoc/>
    public int IsOnScreen(out int pfOnScreen)
    {
        pfOnScreen = ReferenceEquals(documents.Active, Document) ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int CloseFrame(uint grfSaveOptions)
    {
        var unsaved = (__FRAMECLOSE)grfSaveOptions switch
        {
            __FRAMECLOSE.FRAMECLOSE_NoSave      => UnsavedText.Drop,
            __FRAMECLOSE.FRAMECLOSE_SaveIfDirty => UnsavedText.Save,
            _                                   => UnsavedText.Ask
        };

        return UiWait.For(() => documents.CloseAsync(Document, unsaved)) ? VSConstants.S_OK : VSConstants.OLE_E_PROMPTSAVECANCELLED;
    }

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
            __VSFPROPID.VSFPROPID_DocCookie                                      => unchecked((int)cookie),
            __VSFPROPID.VSFPROPID_DocData                                        => window.Data,
            __VSFPROPID.VSFPROPID_DocView                                        => window,
            __VSFPROPID.VSFPROPID_pszMkDocument                                  => Document.Path,
            __VSFPROPID.VSFPROPID_Caption or __VSFPROPID.VSFPROPID_OwnerCaption  => Path.GetFileName(Document.Path),
            __VSFPROPID.VSFPROPID_Hierarchy                                      => projects.OwnerOf(Document.Path)?.Interface,
            __VSFPROPID.VSFPROPID_ItemID                                         => unchecked((int)(projects.OwnerOf(Document.Path)?.Tree.Find(Document.Path)?.Id ?? VSConstants.VSITEMID_NIL)),
            __VSFPROPID.VSFPROPID_FrameMode                                      => VSFRAMEMODE.VSFM_MdiChild,
            __VSFPROPID.VSFPROPID_Type                                           => 1,
            _                                                                    => _properties.GetValueOrDefault(propid)
        };

        return pvar is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetProperty(int propid, object? var)
    {
        if (propid == (int)__VSFPROPID.VSFPROPID_ViewHelper && var is IVsWindowFrameNotify listener)
        {
            return _listeners.Add(listener, out _);
        }

        _properties[propid] = var;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetGuidProperty(int propid, out Guid pguid)
    {
        pguid = Guid.Empty;

        return VSConstants.E_NOTIMPL;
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
        var place = ScreenPlace.Of(window.Editor);
        (screenLeft, screenTop, screenWidth, screenHeight) = place ?? new ScreenPlace(0, 0, 0, 0);

        return place is not null;
    }
}

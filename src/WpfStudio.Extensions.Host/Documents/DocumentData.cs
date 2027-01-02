using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The data behind an open file, which extensions get from the running document table.
/// </summary>
/// <param name="document">The document.</param>
/// <param name="documents">Saves it.</param>
internal class DocumentData(IIdeDocument document, IIdeDocuments documents) : IVsPersistDocData
{
    /// <summary>
    /// The document.
    /// </summary>
    public IIdeDocument Document => document;

    /// <inheritdoc/>
    public int GetGuidEditorType(out Guid pClassID)
    {
        pClassID = Guid.Empty;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsDocDataDirty(out int pfDirty)
    {
        pfDirty = document.IsDirty ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetUntitledDocPath(string pszDocDataPath) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int LoadDocData(string pszMkDocument) => VSConstants.S_OK;

    /// <inheritdoc/>
    public virtual int SaveDocData(VSSAVEFLAGS dwSave, out string pbstrMkDocumentNew, out int pfSaveCanceled)
    {
        pbstrMkDocumentNew = document.Path;
        var isSaved = UiWait.For(() => documents.SaveAsync(document));
        pfSaveCanceled = isSaved ? 0 : 1;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Close() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnRegisterDocData(uint docCookie, IVsHierarchy pHierNew, uint itemidNew) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int RenameDocData(uint grfAttribs, IVsHierarchy pHierNew, uint itemidNew, string pszMkDocumentNew) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int IsDocDataReloadable(out int pfReloadable)
    {
        pfReloadable = 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ReloadDocData(uint grfFlags) => VSConstants.E_NOTIMPL;
}

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The data behind a document window.
/// </summary>
public interface IVsPersistDocData
{
    int GetGuidEditorType(out Guid pClassID);

    int IsDocDataDirty(out int pfDirty);

    int SetUntitledDocPath(string pszDocDataPath);

    int LoadDocData(string pszMkDocument);

    int SaveDocData(VSSAVEFLAGS dwSave, out string pbstrMkDocumentNew, out int pfSaveCanceled);

    int Close();

    int OnRegisterDocData(uint docCookie, IVsHierarchy pHierNew, uint itemidNew);

    int RenameDocData(uint grfAttribs, IVsHierarchy pHierNew, uint itemidNew, string pszMkDocumentNew);

    int IsDocDataReloadable(out int pfReloadable);

    int ReloadDocData(uint grfFlags);
}

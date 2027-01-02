namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How to lock a document.
/// </summary>
[Flags]
public enum _VSRDTFLAGS
{
    RDT_DOCMASK = -3848,
    RDT_NoLock = 0,
    RDT_ReadLock = 1,
    RDT_EditLock = 2,
    RDT_RequestUnlock = 4,
    RDT_LOCKMASK = 7,
    RDT_DontSaveAs = 8,
    RDT_NonCreatable = 16,
    RDT_DontSave = 32,
    RDT_CantSave = 40,
    RDT_DontAutoOpen = 64,
    RDT_CaseSensitive = 128,
    RDT_Unlock_NoSave = 256,
    RDT_Unlock_SaveIfDirty = 512,
    RDT_Unlock_PromptSave = 1024,
    RDT_SAVEMASK = 3840,
    RDT_VirtualDocument = 4096,
    RDT_ProjSlnDocument = 8192,
    RDT_PlaceHolderDoc = 16384,
    RDT_CanBuildFromMemory = 32768,
    RDT_DontAddToMRU = 65536
}

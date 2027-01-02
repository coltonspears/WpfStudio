namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The verdict on saving a file.
/// </summary>
public enum tagVSQuerySaveResult
{
    QSR_SaveOK = 0,
    QSR_NoSave_Cancel = 1,
    QSR_NoSave_UserCanceled = 1,
    QSR_ForceSaveAs = 2,
    QSR_NoSave_Continue = 3,
    QSR_NoSave_NoisyPromptRequired = 4
}

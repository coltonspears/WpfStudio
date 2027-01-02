namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Watches files and folders for changes.
/// </summary>
public interface IVsFileChangeEx
{
    int AdviseFileChange(string pszMkDocument, uint grfFilter, IVsFileChangeEvents pFCE, out uint pvsCookie);

    int UnadviseFileChange(uint vscookie);

    int SyncFile(string pszMkDocument);

    int IgnoreFile(uint vscookie, string pszMkDocument, int fIgnore);

    int AdviseDirChange(string pszDir, int fWatchSubDir, IVsFileChangeEvents pFCE, out uint pvsCookie);

    int UnadviseDirChange(uint vscookie);
}

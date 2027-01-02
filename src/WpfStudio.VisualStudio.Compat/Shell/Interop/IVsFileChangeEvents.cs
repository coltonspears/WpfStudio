namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about changed files.
/// </summary>
public interface IVsFileChangeEvents
{
    int FilesChanged(uint cChanges, string[] rgpszFile, uint[] rggrfChange);

    int DirectoryChanged(string pszDirectory);
}

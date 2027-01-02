namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about an opened folder.
/// </summary>
public interface IVsSolutionEvents7
{
    void OnAfterOpenFolder(string folderPath);

    void OnBeforeCloseFolder(string folderPath);

    void OnQueryCloseFolder(string folderPath, ref int pfCancel);

    void OnAfterCloseFolder(string folderPath);

    void OnAfterLoadAllDeferredProjects();
}

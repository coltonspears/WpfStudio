namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// Something has happened to an opened folder.
/// </summary>
public class FolderEventArgs : EventArgs
{
    public FolderEventArgs(string folderPath)
    {
        FolderPath = folderPath;
    }

    public string FolderPath { get; }
}

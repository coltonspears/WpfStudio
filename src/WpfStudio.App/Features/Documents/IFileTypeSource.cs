namespace WpfStudio.App.Features.Documents;

/// <summary>
/// Knows the types of files that WpfStudio itself doesn't know.
/// </summary>
public interface IFileTypeSource
{
    /// <summary>
    /// Finds the type of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Null when it isn't known here either.</returns>
    FileType? Find(string path);
}

namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// Knows what extensions call the kinds of files.
/// </summary>
public interface IFileKinds
{
    /// <summary>
    /// Finds the kind of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its name, such as "foo". Null when no extension has one for it.</returns>
    string? KindOf(string path);
}

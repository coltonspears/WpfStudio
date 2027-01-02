namespace TodoExtension;

/// <summary>
/// Finds comments about something to do.
/// </summary>
public interface ITodoFinder
{
    /// <summary>
    /// Finds those of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="text">Its text.</param>
    IReadOnlyList<Todo> Find(string path, string text);
}

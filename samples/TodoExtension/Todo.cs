namespace TodoExtension;

/// <summary>
/// A comment about something to do.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Start">Where it begins in the text.</param>
/// <param name="Line">Its line, counted from 1.</param>
/// <param name="Text">What is to be done.</param>
public sealed record Todo(string Path, int Start, int Line, string Text)
{
    /// <summary>
    /// The file's name.
    /// </summary>
    public string File => System.IO.Path.GetFileName(Path);
}

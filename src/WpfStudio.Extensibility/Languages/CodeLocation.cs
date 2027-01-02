namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// A place in a file that code leads to.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column, from 1.</param>
public sealed record CodeLocation(string Path, int Line, int Column);

namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// Where an element is written.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line, counted from 1.</param>
/// <param name="Column">The column, counted from 1.</param>
public sealed record ElementSource(string Path, int Line, int Column);

namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// A row of Solution Explorer that entries can be added to.
/// </summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="Path">The full path of the solution, the project file, the folder or the file.</param>
/// <param name="ProjectPath">The full path of the project that it belongs to. Null for the solution.</param>
public sealed record ExplorerItem(ExplorerItemKind Kind, string Path, string? ProjectPath = null);

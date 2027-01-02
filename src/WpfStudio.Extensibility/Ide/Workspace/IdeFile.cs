namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// A file of a project.
/// </summary>
/// <param name="Path">The full path.</param>
/// <param name="LogicalPath">The place in the project, with folders, as the Solution Explorer shows it.</param>
/// <param name="Kind">What the build does with the file, such as Compile or Content.</param>
public sealed record IdeFile(string Path, string LogicalPath, string Kind);

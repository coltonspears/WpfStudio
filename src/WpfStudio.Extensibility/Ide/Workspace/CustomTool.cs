namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// What a project says about the tool that makes another file from a file.
/// </summary>
/// <param name="Name">The tool, or null when the file has none.</param>
/// <param name="Namespace">The namespace for what it makes.</param>
/// <param name="LastOutput">The name of the file that it made last, or null.</param>
public sealed record CustomTool(string? Name, string Namespace, string? LastOutput);

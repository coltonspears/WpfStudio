namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// A project of the open solution.
/// </summary>
/// <param name="Path">The project file.</param>
/// <param name="Name">The project's name.</param>
public sealed record IdeProject(string Path, string Name)
{
    /// <summary>
    /// The folder with the project file.
    /// </summary>
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

    /// <summary>
    /// The name of what is built, without an extension.
    /// </summary>
    public string AssemblyName { get; init; } = Name;

    /// <summary>
    /// The framework that is built for, such as net10.0-windows. Null when it isn't known yet.
    /// </summary>
    public string? TargetFramework { get; init; }

    /// <summary>
    /// The framework in its long form, such as .NETCoreApp,Version=v10.0. Null when it isn't known yet.
    /// </summary>
    public string? TargetFrameworkMoniker { get; init; }

    /// <summary>
    /// The file that a build makes. Null when it isn't known yet.
    /// </summary>
    public string? OutputFile { get; init; }

    /// <summary>
    /// Whether it can be started.
    /// </summary>
    public bool IsExecutable { get; init; }

    /// <summary>
    /// Whether the project lists only what differs from what the SDK finds by itself.
    /// </summary>
    public bool IsSdkStyle { get; init; } = true;

    /// <summary>
    /// The solution folder it is in, with / between folders. Empty at the top.
    /// </summary>
    public string SolutionFolder { get; init; } = "";

    /// <summary>
    /// The project's files, without those that a build makes.
    /// </summary>
    public IReadOnlyList<IdeFile> Files { get; init; } = [];
}

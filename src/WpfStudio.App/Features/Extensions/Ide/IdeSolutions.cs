using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// Describes a loaded workspace to extensions.
/// </summary>
internal static class IdeSolutions
{
    /// <summary>
    /// Describes a workspace.
    /// </summary>
    /// <param name="workspace">The workspace, or null when none is open.</param>
    /// <returns>The solution, or null.</returns>
    public static IdeSolution? Of(WorkspaceSnapshot? workspace) => workspace is null
        ? null
        : new IdeSolution(workspace.SolutionPath ?? workspace.Path, [.. workspace.Projects.DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).Select(project => Of(project, workspace))]);

    private static IdeProject Of(WorkspaceProject project, WorkspaceSnapshot workspace) => new(project.ProjectPath, project.Name)
    {
        AssemblyName = project.AssemblyName ?? project.Name,
        TargetFramework = project.TargetFramework,
        TargetFrameworkMoniker = project.TargetFrameworkMoniker,
        OutputFile = project.OutputPath,
        IsExecutable = project.IsExecutable,
        IsSdkStyle = project.IsSdkStyle,
        SolutionFolder = workspace.SolutionFolders?.GetValueOrDefault(project.ProjectPath) ?? "",
        Files = [.. project.Files.Where(file => !file.IsGenerated && !file.Path.Equals(project.ProjectPath, StringComparison.OrdinalIgnoreCase)).Select(file => new IdeFile(file.Path, file.LogicalPath ?? LogicalPathOf(file, project), file.Kind))]
    };

    private static string LogicalPathOf(WorkspaceFile file, WorkspaceProject project)
    {
        var relative = System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(project.ProjectPath) ?? "", file.Path);

        return relative.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative) ? file.Name : relative;
    }
}

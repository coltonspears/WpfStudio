using WpfStudio.Contracts;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.App.Features.EfMigrations;

/// <summary>
/// What the EF Core migrations window needs from the shell. The shell owns the projects the workspace evaluated, the build bar's
/// choices, the operation gate that keeps a build and a migration from building the same project at once, the documents that
/// are saved first, and the Output pane the commands write to.
/// </summary>
public interface IEfMigrationsHost
{
    /// <summary>The open solution, solution filter or project file; null without one.</summary>
    string? WorkspacePath { get; }
    IReadOnlyList<WorkspaceProject> WorkspaceProjects { get; }
    /// <summary>The solution's startup project, as the Run toolbar has it.</summary>
    WorkspaceProject? StartupProject { get; }
    /// <summary>The project of the file in the active editor, if any.</summary>
    string? ActiveDocumentProject { get; }
    /// <summary>The solution's configurations and the chosen one, as the Run toolbar lists them.</summary>
    IReadOnlyList<string> Configurations { get; }
    string Configuration { get; }
    /// <summary>The target frameworks of <paramref name="project"/>: the build bar's for the startup project, else those its project file names.</summary>
    Task<IReadOnlyList<string>> TargetFrameworksAsync(WorkspaceProject project, CancellationToken cancellationToken);
    /// <summary>
    /// Runs <paramref name="command"/> with its output in the Output pane under its own name. An exclusive command saves the open
    /// documents first and holds the operation gate while it runs. Null when it did not start: another operation holds the
    /// gate, or saving was cancelled. <paramref name="cancel"/> ends the process.
    /// </summary>
    Task<EfMigrationsRun?> RunAsync(EfMigrationsCommand command, CancellationToken cancel);
    /// <summary>Asks where to save a SQL script, starting from <paramref name="suggestedPath"/>; null when the user cancels.</summary>
    Task<string?> PickScriptPathAsync(string suggestedPath);
    Task<bool> ConfirmAsync(string title, string message);
    Task OpenFileAsync(string path);
    /// <summary>Brings the Output pane forward, where a failed command's details are.</summary>
    void ShowOutput();
    /// <summary>The window opened or closed; the designer's native preview must not cover it.</summary>
    void OverlayChanged(bool open);
}

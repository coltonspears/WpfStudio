using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// What the window is doing now, as far as extensions can react to it.
/// </summary>
public sealed record IdeState
{
    /// <summary>
    /// The open solution or project file, or null.
    /// </summary>
    public string? Solution { get; init; }

    /// <summary>
    /// The opened folder when it holds no solution, or null.
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>
    /// The folder of the open Git repository, or null.
    /// </summary>
    public string? Repository { get; init; }

    /// <summary>
    /// The files of the solution's projects.
    /// </summary>
    public IReadOnlyList<string> Projects { get; init; } = [];

    /// <summary>
    /// Whether a solution is being read.
    /// </summary>
    public bool IsLoading { get; init; }

    /// <summary>
    /// Whether a build runs.
    /// </summary>
    public bool IsBuilding { get; init; }

    /// <summary>
    /// Whether a program is being debugged.
    /// </summary>
    public bool IsDebugging { get; init; }

    /// <summary>
    /// Why that program is paused, or null while it runs.
    /// </summary>
    public PauseReason? Pause { get; init; }

    /// <summary>
    /// The file in the active editor, or null.
    /// </summary>
    public string? ActiveFile { get; init; }

    /// <summary>
    /// The file, folder or project selected in the Solution Explorer, or null.
    /// </summary>
    public string? SelectedPath { get; init; }
}

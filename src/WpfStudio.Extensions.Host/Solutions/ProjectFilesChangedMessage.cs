namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Sent when files of a project came or went.
/// </summary>
/// <param name="Project">The project.</param>
/// <param name="Added">The new files and folders.</param>
/// <param name="Removed">The files and folders that are gone.</param>
internal sealed record ProjectFilesChangedMessage(ProjectObject Project, IReadOnlyList<ProjectNode> Added, IReadOnlyList<ProjectNode> Removed);

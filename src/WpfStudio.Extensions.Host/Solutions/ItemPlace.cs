namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Where a file is in the projects.
/// </summary>
/// <param name="Project">The project. Null for a file that is in none.</param>
/// <param name="Item">The file's number in the project.</param>
internal sealed record ItemPlace(IProjectHierarchy? Project, uint Item);

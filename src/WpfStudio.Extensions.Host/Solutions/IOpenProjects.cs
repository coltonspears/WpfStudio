using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The objects of the open projects. A project keeps its object while it is open, also when its files change.
/// </summary>
internal interface IOpenProjects
{
    /// <summary>
    /// The projects in the order of the solution.
    /// </summary>
    IReadOnlyList<ProjectObject> All { get; }

    /// <summary>
    /// Hears about projects that come and go.
    /// </summary>
    SolutionNotifier Notifier { get; }

    /// <summary>
    /// The object behind what an extension passes. Null when it is none of ours, or the solution itself.
    /// </summary>
    /// <param name="hierarchy">What the extension passes.</param>
    ProjectObject? Find(IVsHierarchy? hierarchy);

    /// <summary>
    /// The project that a file or project file belongs to, or null.
    /// </summary>
    /// <param name="path">The file.</param>
    ProjectObject? OwnerOf(string path);

    /// <summary>
    /// The place of a file in the projects.
    /// </summary>
    /// <param name="path">The file.</param>
    ItemPlace PlaceOf(string? path);
}

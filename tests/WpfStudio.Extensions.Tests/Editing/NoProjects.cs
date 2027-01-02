using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// No solution is open.
/// </summary>
internal sealed class NoProjects : IOpenProjects
{
    /// <inheritdoc/>
    public IReadOnlyList<ProjectObject> All => [];

    /// <inheritdoc/>
    public SolutionNotifier Notifier => throw new NotSupportedException();

    /// <inheritdoc/>
    public ProjectObject? Find(IVsHierarchy? hierarchy) => null;

    /// <inheritdoc/>
    public ProjectObject? OwnerOf(string path) => null;

    /// <inheritdoc/>
    public ItemPlace PlaceOf(string? path) => new(null, VSConstants.VSITEMID_NIL);
}

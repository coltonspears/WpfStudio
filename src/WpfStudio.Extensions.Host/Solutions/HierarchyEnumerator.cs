using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Goes through projects.
/// </summary>
/// <param name="projects">The projects.</param>
internal sealed class HierarchyEnumerator(IReadOnlyList<IVsHierarchy> projects) : ListEnumerator<IVsHierarchy>(projects), IEnumHierarchies
{
    private readonly IReadOnlyList<IVsHierarchy> _projects = projects;

    /// <inheritdoc/>
    public int Clone(out IEnumHierarchies ppenum)
    {
        ppenum = new HierarchyEnumerator(_projects) { Position = Position };

        return VSConstants.S_OK;
    }
}

using System.IO;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>How a project is named to the user.</summary>
internal static class ProjectNames
{
    /// <summary>
    /// The project's name and, apart from it, the framework that a project built for several has in its name: "Contracts(net10.0)"
    /// is Contracts, for net10.0. A project whose own file name ends in brackets keeps them.
    /// </summary>
    public static (string Name, string? Framework) Shown(WorkspaceProject project)
    {
        var name = project.Name;
        var open = name.LastIndexOf('(');
        if (open <= 0 || !name.EndsWith(')')) return (name, null);
        var stem = name[..open].TrimEnd();
        return stem.Equals(Path.GetFileNameWithoutExtension(project.ProjectPath), StringComparison.OrdinalIgnoreCase) ? (stem, name[(open + 1)..^1]) : (name, null);
    }
}

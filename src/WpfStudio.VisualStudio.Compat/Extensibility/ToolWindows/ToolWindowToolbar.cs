using Microsoft.VisualStudio.Extensibility.Commands;

namespace Microsoft.VisualStudio.Extensibility.ToolWindows;

/// <summary>
/// The toolbar of a tool window.
/// </summary>
public sealed record ToolWindowToolbar
{
    public ToolWindowToolbar(ToolbarConfiguration toolbar)
    {
        Toolbar = toolbar;
    }

    public ToolbarConfiguration Toolbar { get; }

    public ToolbarPlacement Placement { get; set; }
}

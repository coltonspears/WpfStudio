namespace Microsoft.VisualStudio.Extensibility.ToolWindows;

/// <summary>
/// What an extension says about a tool window.
/// </summary>
public sealed record ToolWindowConfiguration
{
    public ToolWindowPlacement Placement { get; set; }

    public Dock DockDirection { get; set; }

    public bool AllowAutoCreation { get; set; }

    public ToolWindowToolbar Toolbar { get; set; }

    public ActivationConstraint VisibleWhen { get; set; }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds a tool window.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class ProvideToolWindowAttribute : RegistrationAttribute
{
    public ProvideToolWindowAttribute(Type toolType)
    {
        ToolType = toolType;
    }

    public Type ToolType { get; }

    public VsDockStyle Style { get; set; }

    public string Window { get; set; }

    public ToolWindowOrientation Orientation { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public int PositionX { get; set; }

    public int PositionY { get; set; }

    public bool Transient { get; set; }

    public bool MultiInstances { get; set; }

    public bool DocumentLikeTool { get; set; }

    public int ToolWindowDockStyle { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

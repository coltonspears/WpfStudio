namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Shows a tool window while the IDE is in a state.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideToolWindowVisibilityAttribute : RegistrationAttribute
{
    public ProvideToolWindowVisibilityAttribute(object toolWindow, string commandUIGuid)
    {
        ToolWindow = toolWindow;
        CommandUIGuid = commandUIGuid;
    }

    public object ToolWindow { get; }

    public string CommandUIGuid { get; }

    public string Name { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

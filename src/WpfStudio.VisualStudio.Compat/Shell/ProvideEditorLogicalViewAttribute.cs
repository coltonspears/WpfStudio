namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Names a view that an editor has.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideEditorLogicalViewAttribute : RegistrationAttribute
{
    public ProvideEditorLogicalViewAttribute(object factoryType, string logicalViewGuid)
    {
        FactoryType = factoryType;
        LogicalViewGuid = logicalViewGuid;
    }

    public object FactoryType { get; }

    public string LogicalViewGuid { get; }

    public bool IsTrusted { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

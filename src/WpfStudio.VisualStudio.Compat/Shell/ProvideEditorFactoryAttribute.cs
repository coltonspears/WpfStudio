namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds an editor.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideEditorFactoryAttribute : RegistrationAttribute
{
    public ProvideEditorFactoryAttribute(Type factoryType, short nameResourceID)
    {
        FactoryType = factoryType;
        NameResourceID = nameResourceID;
    }

    public Type FactoryType { get; }

    public short NameResourceID { get; }

    public bool IsToolsOptionPage { get; set; }

    public int CommonPhysicalViewAttributes { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

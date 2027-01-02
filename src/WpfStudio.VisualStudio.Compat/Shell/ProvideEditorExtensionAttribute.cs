namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Opens files with an ending in an editor of the package.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class ProvideEditorExtensionAttribute : RegistrationAttribute
{
    public ProvideEditorExtensionAttribute(object factoryType, string extension, int priority)
    {
        FactoryType = factoryType;
        Extension = extension;
        Priority = priority;
    }

    public object FactoryType { get; }

    public string Extension { get; }

    public int Priority { get; }

    public string ProjectGuid { get; set; }

    public int NameResourceID { get; set; }

    public string TemplateDir { get; set; }

    public string DefaultName { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

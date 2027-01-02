namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Names the resource that holds the menus of a package.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideMenuResourceAttribute : RegistrationAttribute
{
    public ProvideMenuResourceAttribute(string resourceID, int version)
    {
        ResourceID = resourceID;
        Version = version;
    }

    public ProvideMenuResourceAttribute(short resourceID, int version)
    {
        ResourceID = resourceID;
        Version = version;
    }

    public object ResourceID { get; }

    public int Version { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Includes settings in exported ones.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideProfileAttribute : RegistrationAttribute
{
    public ProvideProfileAttribute(Type objectType, string categoryName, string objectName, short categoryResourceID, short objectNameResourceID, bool isToolsOptionPage)
    {
        ObjectType = objectType;
        CategoryName = categoryName;
        ObjectName = objectName;
        CategoryResourceID = categoryResourceID;
        ObjectNameResourceID = objectNameResourceID;
        IsToolsOptionPage = isToolsOptionPage;
    }

    public Type ObjectType { get; }

    public string CategoryName { get; }

    public string ObjectName { get; }

    public short CategoryResourceID { get; }

    public short ObjectNameResourceID { get; }

    public bool IsToolsOptionPage { get; }

    public string AlternateParent { get; set; }

    public short DescriptionResourceID { get; set; }

    public string GroupName { get; set; }

    public ProfileMigrationType MigrationType { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

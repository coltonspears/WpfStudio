namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds a scope for shortcuts.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideKeyBindingTableAttribute : RegistrationAttribute
{
    public ProvideKeyBindingTableAttribute(string tableGuid, short nameResourceID)
    {
        TableGuid = tableGuid;
        NameResourceID = nameResourceID;
    }

    public string TableGuid { get; }

    public short NameResourceID { get; }

    public bool AllowNavKeyBinding { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

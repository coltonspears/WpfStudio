namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Starts a package when the IDE enters a state.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideAutoLoadAttribute : RegistrationAttribute
{
    public ProvideAutoLoadAttribute(string cmdUiContextGuid)
    {
        CmdUiContextGuid = cmdUiContextGuid;
    }

    public ProvideAutoLoadAttribute(string cmdUiContextGuid, PackageAutoLoadFlags flags)
    {
        CmdUiContextGuid = cmdUiContextGuid;
        Flags = flags;
    }

    public string CmdUiContextGuid { get; }

    public PackageAutoLoadFlags Flags { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

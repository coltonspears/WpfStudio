namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Says where a library of an extension is.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideCodeBaseAttribute : RegistrationAttribute
{
    public ProvideCodeBaseAttribute()
    {
    }

    public string AssemblyName { get; set; }

    public string Version { get; set; }

    public string PublicKeyToken { get; set; }

    public string Culture { get; set; }

    public string CodeBase { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Sends requests for older versions of a library to a newer one.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideBindingRedirectionAttribute : RegistrationAttribute
{
    public ProvideBindingRedirectionAttribute()
    {
    }

    public string AssemblyName { get; set; }

    public string OldVersionLowerBound { get; set; }

    public string OldVersionUpperBound { get; set; }

    public string NewVersion { get; set; }

    public string PublicKeyToken { get; set; }

    public string Culture { get; set; }

    public string CodeBase { get; set; }

    public bool GenerateCodeBase { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

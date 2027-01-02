namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Lets the IDE load an extension's own libraries.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideBindingPathAttribute : RegistrationAttribute
{
    public ProvideBindingPathAttribute()
    {
    }

    public string SubPath { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Keeps data of a package in the solution file.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideSolutionPropertiesAttribute : RegistrationAttribute
{
    public ProvideSolutionPropertiesAttribute(string propName)
    {
        PropName = propName;
    }

    public string PropName { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

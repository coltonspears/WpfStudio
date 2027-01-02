namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Names the file that describes a package's settings.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class ProvideSettingsManifestAttribute : RegistrationAttribute
{
    public string PackageRelativeManifestFile { get; set; } = "registration.json";

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

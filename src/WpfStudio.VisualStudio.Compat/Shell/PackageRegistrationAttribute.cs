namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Marks a class as a package.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class PackageRegistrationAttribute : RegistrationAttribute
{
    public PackageRegistrationAttribute()
    {
    }

    public bool UseManagedResourcesOnly { get; set; }

    public bool AllowsBackgroundLoading { get; set; }

    public string SatellitePath { get; set; }

    public RegistrationMethod RegisterUsing { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

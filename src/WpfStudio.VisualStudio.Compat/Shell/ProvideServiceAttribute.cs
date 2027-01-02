namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Offers a service to other packages.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class ProvideServiceAttribute : RegistrationAttribute
{
    public ProvideServiceAttribute(object serviceType)
    {
        ServiceType = serviceType;
    }

    public object ServiceType { get; }

    public string ServiceName { get; set; }

    public bool IsAsyncQueryable { get; set; }

    public bool IsFreeThreaded { get; set; }

    public bool IsCacheable { get; set; }

    public ProvideServiceScope Scope { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

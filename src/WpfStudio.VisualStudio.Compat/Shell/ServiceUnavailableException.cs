namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Says that a service an extension cannot do without isn't there.
/// </summary>
public class ServiceUnavailableException : Exception
{
    public ServiceUnavailableException(Type serviceType)
        : base($"The service {serviceType?.FullName} isn't available in WpfStudio.")
    {
        ServiceType = serviceType;
    }

    public Type ServiceType { get; }
}

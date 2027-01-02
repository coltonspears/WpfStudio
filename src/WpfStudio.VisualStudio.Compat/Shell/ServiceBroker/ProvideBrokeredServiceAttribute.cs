using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// Says that a package offers a service to other extensions.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
[Support(ApiSupport.Partial, "The service can be found once the package runs. Asking for it doesn't start the package.")]
public class ProvideBrokeredServiceAttribute : RegistrationAttribute
{
    public ProvideBrokeredServiceAttribute(string name)
        : this(name, version: null)
    {
    }

    public ProvideBrokeredServiceAttribute(string name, string version)
        : this(name, version, [])
    {
    }

    public ProvideBrokeredServiceAttribute(string name, string version, params Type[] optionalInterfaces)
    {
        Name = name;
        Version = version;
        OptionalInterfaces = optionalInterfaces;
    }

    public string Name { get; }

    public string Version { get; }

    public Type[] OptionalInterfaces { get; }

    public ServiceAudience Audience { get; set; } = ServiceAudience.Process;

    public bool AllowTransitiveGuestClients { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}

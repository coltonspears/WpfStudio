using System.Collections.Immutable;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Which services have come or gone.
/// </summary>
public class BrokeredServicesChangedEventArgs : EventArgs
{
    public BrokeredServicesChangedEventArgs(IImmutableSet<ServiceMoniker> impactedServices)
        : this(impactedServices, otherServicesImpacted: false)
    {
    }

    public BrokeredServicesChangedEventArgs(IImmutableSet<ServiceMoniker> impactedServices, bool otherServicesImpacted)
    {
        ImpactedServices = impactedServices;
        OtherServicesImpacted = otherServicesImpacted;
    }

    public IImmutableSet<ServiceMoniker> ImpactedServices { get; }

    public bool OtherServicesImpacted { get; }
}

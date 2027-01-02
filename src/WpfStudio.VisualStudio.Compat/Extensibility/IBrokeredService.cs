using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// A service that describes itself.
/// </summary>
public interface IBrokeredService : IVisualStudioContributionClass
{
    static abstract BrokeredServiceConfiguration BrokeredServiceConfiguration { get; }

    static abstract ServiceRpcDescriptor ServiceDescriptor { get; }
}

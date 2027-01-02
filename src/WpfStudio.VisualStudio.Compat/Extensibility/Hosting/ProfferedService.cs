using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// A service that an extension offers, kept among its own services until the host takes it.
/// </summary>
/// <param name="Configuration">What it is.</param>
/// <param name="Descriptor">How others name it.</param>
/// <param name="Factory">Makes it. Null when the class in the configuration is made as any other.</param>
internal sealed record ProfferedService(
    BrokeredServiceConfiguration Configuration,
    ServiceRpcDescriptor Descriptor,
    ExtensionCore.ProfferedServiceFactory Factory);

using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What an extension can use of Visual Studio.
/// </summary>
[Guid("73619062-9f15-43c7-adbc-ba5edb38857d")]
public class VisualStudioExtensibility : ExtensibilityPoint
{
    internal VisualStudioExtensibility(IModelServices services)
    {
        Services = services;
        ServiceBroker = services.Broker;
    }

    internal IModelServices Services { get; }
}

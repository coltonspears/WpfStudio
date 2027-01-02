using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// What WpfStudio does for an extension of the newer model.
/// </summary>
internal interface IModelServices
{
    IShellServices Shell { get; }

    IOutputServices Output { get; }

    IDocumentServices Documents { get; }

    IEditorServices Editor { get; }

    IServiceBroker Broker { get; }
}

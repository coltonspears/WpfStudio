using Microsoft.VisualStudio.Extensibility.Documents;
using Microsoft.VisualStudio.Extensibility.Shell;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// The parts of Visual Studio that extensions use.
/// </summary>
public static class ExtensibilityPoints
{
    public static ShellExtensibility Shell(this VisualStudioExtensibility extensibility) => new(extensibility.Services.Shell) { ServiceBroker = extensibility.ServiceBroker };

    public static ViewsExtensibility Views(this VisualStudioExtensibility extensibility) => new(extensibility.Services.Output) { ServiceBroker = extensibility.ServiceBroker };

    public static DocumentsExtensibility Documents(this VisualStudioExtensibility extensibility) => new(extensibility.Services.Documents) { ServiceBroker = extensibility.ServiceBroker };
}

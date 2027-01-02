using Microsoft.VisualStudio.Extensibility.Editor;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// The editor for extensions.
/// </summary>
public static class VisualStudioExtensibilityExtensions
{
    public static EditorExtensibility Editor(this VisualStudioExtensibility extensibility) => new(extensibility.Services.Editor) { ServiceBroker = extensibility.ServiceBroker };
}

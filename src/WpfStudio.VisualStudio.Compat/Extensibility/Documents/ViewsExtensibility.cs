using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility.Documents;

/// <summary>
/// Visual Studio's own windows.
/// </summary>
public class ViewsExtensibility : ExtensibilityPoint
{
    internal ViewsExtensibility(IOutputServices output)
    {
        Output = new OutputWindowExtensibility(output);
    }

    public OutputWindowExtensibility Output { get; }
}

using System.Windows;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;

/// <summary>
/// An element that an extension has made itself.
/// </summary>
public sealed class WpfControlWrapper : ILocalControlWrapper
{
    public WpfControlWrapper(FrameworkElement frameworkElement)
    {
        Element = frameworkElement;
    }

    internal FrameworkElement Element { get; }

    public void Dispose()
    {
    }
}

using Microsoft.ServiceHub.Framework;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// A part of Visual Studio that extensions use.
/// </summary>
public abstract class ExtensibilityPoint : IDisposable
{
    public bool IsDisposed { get; private set; }

    public IServiceBroker ServiceBroker { get; internal init; }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        IsDisposed = true;
    }
}

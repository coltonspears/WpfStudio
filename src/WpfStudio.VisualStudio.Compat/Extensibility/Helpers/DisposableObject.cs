namespace Microsoft.VisualStudio.Extensibility.Helpers;

/// <summary>
/// Something that is to be disposed of.
/// </summary>
public class DisposableObject : IDisposable, IDisposableObservable
{
    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }

    protected virtual void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            DisposeManagedResources();
        }

        DisposeNativeResources();
    }

    protected virtual void DisposeManagedResources()
    {
    }

    protected virtual void DisposeNativeResources()
    {
    }
}

using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Something that an extension adds.
/// </summary>
public abstract class ExtensionPart : IDisposable, IVisualStudioContributionClass
{
    protected ExtensionPart()
        : this(Creation.Current?.Extension, Creation.Current?.Extensibility)
    {
    }

    protected ExtensionPart(ExtensionCore container, VisualStudioExtensibility extensibility)
    {
        Container = container;
        Extensibility = extensibility;
    }

    public VisualStudioExtensibility Extensibility { get; }

    public bool IsDisposed { get; private set; }

    protected ExtensionCore Container { get; }

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }

    internal Task StartAsync(CancellationToken cancellationToken) => InitializeAsync(cancellationToken);

    protected virtual Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual void Dispose(bool isDisposing)
    {
    }
}

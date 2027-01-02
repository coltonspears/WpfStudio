using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Extensibility.UI;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.ToolWindows;

/// <summary>
/// A tool window that an extension adds.
/// </summary>
public abstract class ToolWindow : NotifyPropertyChangedObject, IDisposable, IVisualStudioContributionClass
{
    protected ToolWindow()
        : this(Creation.Current?.Extensibility)
    {
    }

    protected ToolWindow(VisualStudioExtensibility extensibility)
    {
        Extensibility = extensibility;
    }

    public string Title
    {
        get;
        protected set => SetProperty(ref field, value);
    }

    [CompileTimeEvaluation]
    public abstract ToolWindowConfiguration ToolWindowConfiguration { get; }

    protected VisualStudioExtensibility Extensibility { get; }

    public abstract Task<IRemoteUserControl> GetContentAsync(CancellationToken cancellationToken);

    public virtual Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public virtual Task OnShowAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public virtual Task OnHideAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ShowAsync(bool activate, CancellationToken cancellationToken) => Extensibility.Services.Shell.ShowToolWindowAsync(GetType(), cancellationToken);

    public Task HideAsync(CancellationToken cancellationToken) => Extensibility.Services.Shell.HideToolWindowAsync(GetType(), cancellationToken);

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }
}

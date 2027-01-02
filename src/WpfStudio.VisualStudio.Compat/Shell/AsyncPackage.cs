using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A package that starts without holding up the window.
/// </summary>
public abstract class AsyncPackage : Package, IAsyncServiceProvider, IAsyncServiceContainer, IVsAsyncToolWindowFactoryProvider
{
    private readonly System.Threading.CancellationTokenSource _disposal = new();
    private readonly Dictionary<string, AsyncServiceCreatorCallback> _creators = [];

    protected AsyncPackage()
    {
        JoinableTaskCollection = ThreadHelper.JoinableTaskContext.CreateCollection();
        JoinableTaskFactory = ThreadHelper.JoinableTaskContext.CreateFactory(JoinableTaskCollection);
    }

    public Threading.JoinableTaskFactory JoinableTaskFactory { get; }

    public System.Threading.CancellationToken DisposalToken => _disposal.Token;

    protected Threading.JoinableTaskCollection JoinableTaskCollection { get; }

    public void AddService(Type serviceType, AsyncServiceCreatorCallback callback)
    {
        AddService(serviceType, callback, false);
    }

    public void AddService(Type serviceType, AsyncServiceCreatorCallback callback, bool promote)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        _creators[serviceType.FullName] = callback;
        if (promote)
        {
            ServiceProvider.Shared?.Add(serviceType, () => GetService(serviceType));
        }
    }

    public void RemoveService(Type serviceType)
    {
        RemoveService(serviceType, false);
    }

    public void RemoveService(Type serviceType, bool promote)
    {
        _creators.Remove(serviceType.FullName);
        ((IServiceContainer)this).RemoveService(serviceType, promote);
    }

    public async System.Threading.Tasks.Task<object> GetServiceAsync(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (_creators.Remove(serviceType.FullName, out var create))
        {
            AddShared(serviceType, await create(this, DisposalToken, serviceType).ConfigureAwait(false), false);
        }

        return base.GetService(serviceType);
    }

    public System.Threading.Tasks.Task<object> GetServiceAsync(Type serviceType, bool swallowExceptions)
    {
        return GetServiceAsync(serviceType);
    }

    public async System.Threading.Tasks.Task<TInterface> GetServiceAsync<TService, TInterface>(bool throwOnFailure, System.Threading.CancellationToken cancellationToken)
        where TInterface : class
    {
        var service = await GetServiceAsync(typeof(TService)).ConfigureAwait(false) as TInterface;
        return service is null && throwOnFailure ? throw new ServiceUnavailableException(typeof(TService)) : service;
    }

    public async System.Threading.Tasks.Task<ToolWindowPane> ShowToolWindowAsync(Type toolWindowType, int id, bool create, System.Threading.CancellationToken cancellationToken)
    {
        var pane = await FindToolWindowAsync(toolWindowType, id, create, cancellationToken).ConfigureAwait(true);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        (pane?.Frame as IVsWindowFrame)?.Show();
        return pane;
    }

    public async System.Threading.Tasks.Task<ToolWindowPane> FindToolWindowAsync(Type toolWindowType, int id, bool create, System.Threading.CancellationToken cancellationToken)
    {
        return await FindWindowPaneAsync(toolWindowType, id, create, cancellationToken).ConfigureAwait(false) as ToolWindowPane;
    }

    public async System.Threading.Tasks.Task<WindowPane> FindWindowPaneAsync(Type toolWindowType, int id, bool create, System.Threading.CancellationToken cancellationToken)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        var existing = FindWindowPane(toolWindowType, id, false);
        if (existing is not null || !create)
        {
            return existing;
        }

        // A package that prepares its windows says so through the factory it hands out.
        if (GetAsyncToolWindowFactory(toolWindowType.GUID) is null)
        {
            return CreateToolWindow(toolWindowType, id);
        }

        var context = await InitializeToolWindowAsync(toolWindowType, id, cancellationToken).ConfigureAwait(true);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        return CreateToolWindow(toolWindowType, id, context);
    }

    public virtual IVsAsyncToolWindowFactory GetAsyncToolWindowFactory(Guid toolWindowType)
    {
        return null;
    }

    internal System.Threading.Tasks.Task InitializeCoreAsync(IProgress<ServiceProgressData> progress)
    {
        return InitializeAsync(DisposalToken, progress);
    }

    internal System.Threading.Tasks.Task AfterLoadedAsync()
    {
        return OnAfterPackageLoadedAsync(DisposalToken);
    }

    internal string TitleOf(Type toolWindowType, int id)
    {
        return GetToolWindowTitle(toolWindowType, id);
    }

    protected sealed override void Initialize()
    {
    }

    protected virtual System.Threading.Tasks.Task InitializeAsync(System.Threading.CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        return System.Threading.Tasks.Task.CompletedTask;
    }

    protected virtual System.Threading.Tasks.Task OnAfterPackageLoadedAsync(System.Threading.CancellationToken cancellationToken)
    {
        return System.Threading.Tasks.Task.CompletedTask;
    }

    protected virtual string GetToolWindowTitle(Type toolWindowType, int id)
    {
        return null;
    }

    protected virtual System.Threading.Tasks.Task<object> InitializeToolWindowAsync(Type toolWindowType, int id, System.Threading.CancellationToken cancellationToken)
    {
        return System.Threading.Tasks.Task.FromResult(ToolWindowCreationContext.Unspecified);
    }

    protected override object GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return _creators.ContainsKey(serviceType.FullName)
            ? ThreadHelper.JoinableTaskFactory.Run(() => GetServiceAsync(serviceType))
            : base.GetService(serviceType);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposal.Cancel();
        }

        base.Dispose(disposing);
    }
}

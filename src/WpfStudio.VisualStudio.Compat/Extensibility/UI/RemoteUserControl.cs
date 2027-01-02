using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Something to show, as XAML and the data that it is bound to.
/// </summary>
public abstract class RemoteUserControl : IRemoteUserControl
{
    protected RemoteUserControl(object dataContext)
        : this(dataContext, null)
    {
    }

    protected RemoteUserControl(object dataContext, SynchronizationContext synchronizationContext)
    {
        DataContext = dataContext;
        ResourceDictionaries = new ResourceDictionaryCollection(GetType().Assembly);
    }

    protected RemoteUserControl(object dataContext, VisualStudioExtensibility extensibility, SynchronizationContext synchronizationContext = null, TraceSource logger = null)
        : this(dataContext, synchronizationContext)
    {
    }

    public object DataContext { get; }

    internal IReadOnlyCollection<string> Resources => ResourceDictionaries;

    protected ResourceDictionaryCollection ResourceDictionaries { get; }

    public virtual Task<string> GetXamlAsync(CancellationToken cancellationToken)
    {
        for (var type = GetType(); type is not null && type != typeof(RemoteUserControl); type = type.BaseType)
        {
            if (EmbeddedText.Read(type.Assembly, $"{type.FullName}.xaml") is { } xaml)
            {
                return Task.FromResult(xaml);
            }
        }

        throw new FileNotFoundException($"There is no embedded file {GetType().FullName}.xaml.");
    }

    public virtual Task ControlLoadedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }
}

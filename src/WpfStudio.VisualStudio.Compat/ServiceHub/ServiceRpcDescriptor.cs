using System.Diagnostics;
using Microsoft.VisualStudio.Threading;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Names a service and the way to talk to it. Here extensions call each other directly, so only the name counts.
/// </summary>
public abstract class ServiceRpcDescriptor
{
    protected ServiceRpcDescriptor(ServiceMoniker serviceMoniker, Type clientInterface)
    {
        ArgumentNullException.ThrowIfNull(serviceMoniker);
        Moniker = serviceMoniker;
        ClientInterface = clientInterface;
    }

    protected ServiceRpcDescriptor(ServiceRpcDescriptor copyFrom)
    {
        ArgumentNullException.ThrowIfNull(copyFrom);
        Moniker = copyFrom.Moniker;
        ClientInterface = copyFrom.ClientInterface;
        TraceSource = copyFrom.TraceSource;
        JoinableTaskFactory = copyFrom.JoinableTaskFactory;
    }

    public ServiceMoniker Moniker { get; private set; }

    public abstract string Protocol { get; }

    public TraceSource TraceSource { get; private set; }

    public JoinableTaskFactory JoinableTaskFactory { get; private set; }

    public Type ClientInterface { get; }

    public ServiceRpcDescriptor WithTraceSource(TraceSource traceSource) => With(copy => copy.TraceSource = traceSource);

    public ServiceRpcDescriptor WithJoinableTaskFactory(JoinableTaskFactory joinableTaskFactory) => With(copy => copy.JoinableTaskFactory = joinableTaskFactory);

    public ServiceRpcDescriptor WithServiceMoniker(ServiceMoniker moniker) => With(copy => copy.Moniker = moniker);

    protected abstract ServiceRpcDescriptor Clone();

    private ServiceRpcDescriptor With(Action<ServiceRpcDescriptor> change)
    {
        var copy = Clone();
        change(copy);

        return copy;
    }
}

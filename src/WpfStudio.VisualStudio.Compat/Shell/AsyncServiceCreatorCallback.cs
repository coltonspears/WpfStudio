namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Makes a service when it is first asked for.
/// </summary>
public delegate System.Threading.Tasks.Task<object> AsyncServiceCreatorCallback(IAsyncServiceContainer container, System.Threading.CancellationToken cancellationToken, Type serviceType);

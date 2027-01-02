namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Takes services that are made when first asked for.
/// </summary>
public interface IAsyncServiceContainer
{
    void AddService(Type serviceType, AsyncServiceCreatorCallback callback);

    void AddService(Type serviceType, AsyncServiceCreatorCallback callback, bool promote);

    void RemoveService(Type serviceType);

    void RemoveService(Type serviceType, bool promote);
}

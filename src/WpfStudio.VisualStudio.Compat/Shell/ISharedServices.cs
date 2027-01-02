namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The services that packages share with each other.
/// </summary>
internal interface ISharedServices
{
    void Add(Type serviceType, Func<object> create);

    void Remove(Type serviceType);
}

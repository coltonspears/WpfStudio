namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Stands in while no services are there.
/// </summary>
internal sealed class NoServices : IServiceProvider
{
    public static NoServices Instance { get; } = new();

    public object GetService(Type serviceType)
    {
        return null;
    }
}

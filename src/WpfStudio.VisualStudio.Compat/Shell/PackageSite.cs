namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The site of an options page, through which it reaches its package.
/// </summary>
internal sealed class PackageSite(System.ComponentModel.IComponent component, IServiceProvider services) : System.ComponentModel.ISite
{
    public System.ComponentModel.IComponent Component { get; } = component;

    public System.ComponentModel.IContainer Container => null;

    public bool DesignMode => false;

    public string Name { get; set; }

    public object GetService(Type serviceType)
    {
        return services.GetService(serviceType);
    }
}

using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// What a custom tool can ask for: the file it works on, and the services of the window.
/// </summary>
/// <param name="item">The file in the automation model.</param>
internal sealed class GeneratorSite(EnvDTE.ProjectItem? item) : IServiceProvider, Microsoft.VisualStudio.OLE.Interop.IServiceProvider
{
    /// <inheritdoc/>
    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(EnvDTE.ProjectItem))
        {
            return item;
        }

        return serviceType == typeof(EnvDTE.Project) ? item?.ContainingProject : ServiceProvider.GlobalProvider.GetService(serviceType);
    }

    /// <inheritdoc/>
    public int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject)
    {
        ppvObject = IntPtr.Zero;
        if (item is null || guidService != typeof(EnvDTE.ProjectItem).GUID)
        {
            return VSConstants.E_NOINTERFACE;
        }

        ppvObject = Marshal.GetIUnknownForObject(item);

        return VSConstants.S_OK;
    }
}

using System.Runtime.InteropServices;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.TextTemplating.VSHost;

/// <summary>
/// A generator that can ask for the file it works on and for the services of the IDE.
/// </summary>
public abstract class BaseCodeGeneratorWithSite : BaseCodeGenerator, IObjectWithSite
{
    private object _site;

    protected ServiceProvider GlobalServiceProvider => ServiceProvider.GlobalProvider;

    protected ServiceProvider SiteServiceProvider { get; private set; }

    protected EnvDTE.DTE Dte => GlobalServiceProvider.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;

    protected IVsErrorList ErrorList => GlobalServiceProvider.GetService(typeof(SVsErrorList)) as IVsErrorList;

    public virtual void SetSite(object pUnkSite)
    {
        _site = pUnkSite;
        SiteServiceProvider = pUnkSite is System.IServiceProvider services ? new ServiceProvider(services) : ServiceProvider.GlobalProvider;
    }

    public virtual void GetSite(ref Guid riid, out IntPtr ppvSite)
    {
        var unknown = Marshal.GetIUnknownForObject(_site ?? throw new InvalidOperationException("There is no site."));
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in riid, out ppvSite));
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    protected object GetService(Type service)
    {
        return SiteServiceProvider?.GetService(service);
    }

    protected object GetService(Guid service)
    {
        return Array.Find(typeof(BaseCodeGeneratorWithSite).Assembly.GetExportedTypes(), type => type.GUID == service && GetService(type) is not null) is { } named ? GetService(named) : null;
    }
}

using System.ComponentModel.Design;
using System.IO;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Win32;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A package of commands, windows, options and services.
/// </summary>
public abstract class Package : IVsPackage, IVsToolWindowFactory, IServiceContainer, OLE.Interop.IServiceProvider, OLE.Interop.IOleCommandTarget, IServiceProvider, IDisposable
{
    private readonly Dictionary<string, object> _services = [];
    private readonly Dictionary<Type, DialogPage> _pages = [];
    private readonly Dictionary<(Type Type, int Id), WindowPane> _windows = [];
    private readonly List<string> _optionKeys = [];

    protected Package()
    {
        AddOwn(typeof(IMenuCommandService), new OleMenuCommandService(this));
        AddOwn(typeof(OleMenuCommandService), _services[typeof(IMenuCommandService).FullName]);
    }

    public bool Zombied { get; private set; }

    public RegistryKey ApplicationRegistryRoot => PackageFolders.OpenRegistry(GetType(), "Configuration");

    public RegistryKey UserRegistryRoot => PackageFolders.OpenRegistry(GetType(), "User");

    public string UserDataPath => PackageFolders.Roaming;

    public string UserLocalDataPath => PackageFolders.Local;

    internal IReadOnlyList<string> OptionKeys => _optionKeys;

    internal OleMenuCommandService MenuCommands => (OleMenuCommandService)_services[typeof(IMenuCommandService).FullName];

    public static object GetGlobalService(Type serviceType)
    {
        return ServiceProvider.GlobalProvider.GetService(serviceType);
    }

    public object CreateInstance(ref Guid clsid, ref Guid iid, Type type)
    {
        // Visual Studio makes the object that its registry names. WpfStudio has only the class itself to go by.
        return type.IsAbstract ? null : Activator.CreateInstance(type);
    }

    void IServiceContainer.AddService(Type serviceType, object serviceInstance)
    {
        AddShared(serviceType, serviceInstance, false);
    }

    void IServiceContainer.AddService(Type serviceType, object serviceInstance, bool promote)
    {
        AddShared(serviceType, serviceInstance, promote);
    }

    void IServiceContainer.AddService(Type serviceType, ServiceCreatorCallback callback)
    {
        AddShared(serviceType, callback, false);
    }

    void IServiceContainer.AddService(Type serviceType, ServiceCreatorCallback callback, bool promote)
    {
        AddShared(serviceType, callback, promote);
    }

    void IServiceContainer.RemoveService(Type serviceType)
    {
        _services.Remove(serviceType.FullName);
    }

    void IServiceContainer.RemoveService(Type serviceType, bool promote)
    {
        _services.Remove(serviceType.FullName);
        if (promote)
        {
            ServiceProvider.Shared?.Remove(serviceType);
        }
    }

    object IServiceProvider.GetService(Type serviceType)
    {
        return GetService(serviceType);
    }

    int OLE.Interop.IServiceProvider.QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject)
    {
        ppvObject = IntPtr.Zero;
        return VSConstants.E_NOINTERFACE;
    }

    int OLE.Interop.IOleCommandTarget.QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLE.Interop.OLECMD[] prgCmds, IntPtr pCmdText)
    {
        return ((OLE.Interop.IOleCommandTarget)MenuCommands).QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText);
    }

    int OLE.Interop.IOleCommandTarget.Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
    {
        return ((OLE.Interop.IOleCommandTarget)MenuCommands).Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut);
    }

    int IVsPackage.SetSite(OLE.Interop.IServiceProvider psp)
    {
        return VSConstants.S_OK;
    }

    int IVsPackage.QueryClose(out int pfCanClose)
    {
        var result = QueryClose(out var canClose);
        pfCanClose = canClose ? 1 : 0;
        return result;
    }

    int IVsPackage.Close()
    {
        ((IDisposable)this).Dispose();
        return VSConstants.S_OK;
    }

    int IVsPackage.GetAutomationObject(string pszPropName, out object ppDisp)
    {
        ppDisp = GetAutomationObject(pszPropName);
        return ppDisp is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    int IVsPackage.CreateTool(ref Guid rguidPersistenceSlot)
    {
        return CreateTool(ref rguidPersistenceSlot);
    }

    int IVsPackage.ResetDefaults(uint grfFlags)
    {
        return VSConstants.S_OK;
    }

    int IVsPackage.GetPropertyPage(ref Guid rguidPage, VSPROPSHEETPAGE[] ppage)
    {
        return VSConstants.E_NOTIMPL;
    }

    int IVsToolWindowFactory.CreateToolWindow(ref Guid toolWindowType, uint id)
    {
        return CreateToolWindow(ref toolWindowType, (int)id);
    }

    void IDisposable.Dispose()
    {
        if (Zombied)
        {
            return;
        }

        Zombied = true;
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    public ToolWindowPane FindToolWindow(Type toolWindowType, int id, bool create)
    {
        return FindWindowPane(toolWindowType, id, create) as ToolWindowPane;
    }

    public WindowPane FindWindowPane(Type toolWindowType, int id, bool create)
    {
        if (_windows.TryGetValue((toolWindowType, id), out var existing))
        {
            return existing;
        }

        return create ? CreateToolWindow(toolWindowType, id) : null;
    }

    public void ShowOptionPage(Type optionsPageType)
    {
        ServiceProvider.Host?.ShowOptionsPage(optionsPageType);
    }

    public IVsOutputWindowPane GetOutputPane(Guid page, string caption)
    {
        var output = (IVsOutputWindow)GetService(typeof(SVsOutputWindow));
        if (ErrorHandler.Failed(output.GetPane(ref page, out var pane)) || pane is null)
        {
            output.CreatePane(ref page, caption, 1, 1);
            output.GetPane(ref page, out pane);
        }

        return pane;
    }

    public int GetProviderLocale()
    {
        return System.Globalization.CultureInfo.CurrentUICulture.LCID;
    }

    internal void InitializeCore()
    {
        Initialize();
    }

    internal int CreateToolWindowCore(Guid toolWindowType, int id)
    {
        return CreateToolWindow(ref toolWindowType, id);
    }

    internal DialogPage FindDialogPage(Type dialogPageType)
    {
        return GetDialogPage(dialogPageType);
    }

    internal void LoadOptions(string key, Stream stream)
    {
        OnLoadOptions(key, stream);
    }

    internal void SaveOptions(string key, Stream stream)
    {
        OnSaveOptions(key, stream);
    }

    internal void Keep(WindowPane pane, int id)
    {
        _windows[(pane.GetType(), id)] = pane;
    }

    protected void AddOptionKey(string name)
    {
        _optionKeys.Add(name);
    }

    protected virtual void OnLoadOptions(string key, Stream stream)
    {
    }

    protected virtual void OnSaveOptions(string key, Stream stream)
    {
    }

    protected virtual void Initialize()
    {
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        foreach (var pane in _windows.Values)
        {
            pane.Dispose();
        }

        foreach (var page in _pages.Values)
        {
            page.Dispose();
        }

        _windows.Clear();
        _pages.Clear();
    }

    protected virtual int QueryClose(out bool canClose)
    {
        canClose = true;
        return VSConstants.S_OK;
    }

    protected virtual object GetAutomationObject(string name)
    {
        return null;
    }

    protected virtual object GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (_services.TryGetValue(serviceType.FullName, out var service))
        {
            if (service is ServiceCreatorCallback create)
            {
                service = create(this, serviceType);
                _services[serviceType.FullName] = service;
            }

            return service;
        }

        return serviceType == typeof(IServiceContainer) || serviceType == typeof(IServiceProvider) || serviceType.IsInstanceOfType(this) && typeof(Package).IsAssignableFrom(serviceType)
            ? this
            : ServiceProvider.GlobalProvider.GetService(serviceType);
    }

    protected DialogPage GetDialogPage(Type dialogPageType)
    {
        if (_pages.TryGetValue(dialogPageType, out var page))
        {
            return page;
        }

        page = (DialogPage)Activator.CreateInstance(dialogPageType);
        page.Site = new PackageSite(page, this);
        _pages[dialogPageType] = page;
        page.LoadSettingsFromStorage();
        return page;
    }

    protected virtual int CreateTool(ref Guid persistenceSlot)
    {
        return CreateToolWindow(ref persistenceSlot, 0);
    }

    protected virtual int CreateToolWindow(ref Guid toolWindowType, int id)
    {
        foreach (var tool in PackageAttributes.ToolWindows(GetType()))
        {
            if (tool.ToolType.GUID == toolWindowType)
            {
                FindWindowPane(tool.ToolType, id, true);
                return VSConstants.S_OK;
            }
        }

        return VSConstants.E_FAIL;
    }

    protected WindowPane CreateToolWindow(Type toolWindowType, int id)
    {
        return Adopt(InstantiateToolWindow(toolWindowType), id);
    }

    protected WindowPane CreateToolWindow(Type toolWindowType, int id, object context)
    {
        return Adopt(InstantiateToolWindow(toolWindowType, context), id);
    }

    protected virtual WindowPane InstantiateToolWindow(Type toolWindowType)
    {
        return (WindowPane)Activator.CreateInstance(toolWindowType);
    }

    protected virtual WindowPane InstantiateToolWindow(Type toolWindowType, object context)
    {
        return context is null || context == ToolWindowCreationContext.Unspecified
            ? InstantiateToolWindow(toolWindowType)
            : (WindowPane)Activator.CreateInstance(toolWindowType, context);
    }

    private protected void AddShared(Type serviceType, object service, bool promote)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        AddOwn(serviceType, service);
        if (promote)
        {
            ServiceProvider.Shared?.Add(serviceType, () => GetService(serviceType));
        }
    }

    private WindowPane Adopt(WindowPane pane, int id)
    {
        Keep(pane, id);
        pane.Connect(this, id);
        return pane;
    }

    private void AddOwn(Type serviceType, object service)
    {
        _services[serviceType.FullName] = service;
    }

    /// <summary>
    /// What a window gets when its package has nothing for it.
    /// </summary>
    public static class ToolWindowCreationContext
    {
        public static readonly object Unspecified = new();
    }
}

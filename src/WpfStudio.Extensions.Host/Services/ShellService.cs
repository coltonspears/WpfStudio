using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Packages;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The program itself: its properties and the packages in it.
/// </summary>
/// <param name="packages">The packages of all extensions.</param>
public sealed class ShellService(IPackageTable packages) : IVsShell, IVsShell5, IVsShell7
{
    private readonly Registrations<IVsShellPropertyEvents> _propertyListeners = new();
    private readonly Registrations<IVsBroadcastMessageEvents> _messageListeners = new();
    private readonly InfoBarHost _infoBarHost = new();

    /// <inheritdoc/>
    public int GetPackageEnum(out object? ppenum)
    {
        ppenum = null;

        return VSConstants.E_NOTIMPL;
    }

    /// <inheritdoc/>
    public int GetProperty(int propid, out object? pvar)
    {
        pvar = propid switch
        {
            (int)__VSSPROPID.VSSPROPID_InstallDirectory                 => AppContext.BaseDirectory,
            (int)__VSSPROPID.VSSPROPID_VirtualRegistryRoot              => @"Software\WpfStudio\Extensions",
            (int)__VSSPROPID.VSSPROPID_Zombie                           => false,
            (int)__VSSPROPID.VSSPROPID_IsInCommandLineMode              => false,
            (int)__VSSPROPID4.VSSPROPID_ShellInitialized                => true,
            (int)__VSSPROPID5.VSSPROPID_ReleaseVersion                  => "18.0.0 (WpfStudio)",
            (int)__VSSPROPID5.VSSPROPID_ReleaseDescription              => "WpfStudio",
            (int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost           => _infoBarHost,
            _                                                           => null
        };

        return pvar is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetProperty(int propid, object var) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int AdviseBroadcastMessages(IVsBroadcastMessageEvents pSink, out uint pdwCookie) => _messageListeners.Add(pSink, out pdwCookie);

    /// <inheritdoc/>
    public int UnadviseBroadcastMessages(uint dwCookie) => _messageListeners.Remove(dwCookie);

    /// <inheritdoc/>
    public int AdviseShellPropertyChanges(IVsShellPropertyEvents pSink, out uint pdwCookie) => _propertyListeners.Add(pSink, out pdwCookie);

    /// <inheritdoc/>
    public int UnadviseShellPropertyChanges(uint dwCookie) => _propertyListeners.Remove(dwCookie);

    /// <inheritdoc/>
    public int LoadPackage(ref Guid guidPackage, out IVsPackage? ppPackage)
    {
        ppPackage = null;
        if (packages.Find(guidPackage) is not { } package)
        {
            return VSConstants.E_FAIL;
        }

        ppPackage = Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.Run(() => package.StartAsync());

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsPackageInstalled(ref Guid guidPackage, out int pfInstalled)
    {
        pfInstalled = packages.Find(guidPackage) is null ? 0 : 1;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsPackageLoaded(ref Guid guidPackage, out IVsPackage? ppPackage)
    {
        ppPackage = packages.Find(guidPackage)?.Package;

        return ppPackage is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int LoadPackageString(ref Guid guidPackage, uint resid, out string? pbstrOut)
    {
        pbstrOut = packages.Find(guidPackage)?.Package is { } package ? PackageTexts.Find(package.GetType().Assembly, resid) : null;

        return pbstrOut is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public IVsPackage LoadPackageWithContext(ref Guid packageGuid, int reason, ref Guid context)
    {
        ErrorHandler.ThrowOnFailure(LoadPackage(ref packageGuid, out var package));

        return package ?? throw new InvalidOperationException($"The package {packageGuid} did not start.");
    }

    /// <inheritdoc/>
    public IVsTask LoadPackageAsync(ref Guid guidPackage)
    {
        var package = packages.Find(guidPackage) ?? throw new InvalidOperationException($"There is no package {guidPackage}.");

        return new RunningTask(StartAsync(package));
    }

    private static async Task<object?> StartAsync(RunningPackage package) => await package.StartAsync();
}

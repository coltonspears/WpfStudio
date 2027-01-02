namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The IDE itself: its packages and properties.
/// </summary>
public interface IVsShell
{
    int GetPackageEnum(out object ppenum);

    int GetProperty(int propid, out object pvar);

    int SetProperty(int propid, object var);

    int AdviseBroadcastMessages(IVsBroadcastMessageEvents pSink, out uint pdwCookie);

    int UnadviseBroadcastMessages(uint dwCookie);

    int AdviseShellPropertyChanges(IVsShellPropertyEvents pSink, out uint pdwCookie);

    int UnadviseShellPropertyChanges(uint dwCookie);

    int LoadPackage(ref Guid guidPackage, out IVsPackage ppPackage);

    int IsPackageInstalled(ref Guid guidPackage, out int pfInstalled);

    int IsPackageLoaded(ref Guid guidPackage, out IVsPackage ppPackage);

    int LoadPackageString(ref Guid guidPackage, uint resid, out string pbstrOut);
}

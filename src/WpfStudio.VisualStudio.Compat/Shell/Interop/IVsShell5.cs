namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the IDE: loading packages.
/// </summary>
public interface IVsShell5
{
    IVsPackage LoadPackageWithContext(ref Guid packageGuid, int reason, ref Guid context);
}

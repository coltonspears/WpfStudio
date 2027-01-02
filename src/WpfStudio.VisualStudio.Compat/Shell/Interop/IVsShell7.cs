namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the IDE: loading packages without waiting.
/// </summary>
public interface IVsShell7
{
    IVsTask LoadPackageAsync(ref Guid guidPackage);
}

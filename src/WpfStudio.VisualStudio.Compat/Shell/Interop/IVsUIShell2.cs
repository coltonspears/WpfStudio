namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the window: colours and saving.
/// </summary>
public interface IVsUIShell2
{
    int GetVSSysColorEx(int dwSysColIndex, out uint pdwRGBval);
}

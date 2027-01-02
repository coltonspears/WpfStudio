namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the window: the tool windows and editors in it.
/// </summary>
public interface IVsUIShell4
{
    int GetWindowEnum(uint type, out IEnumWindowFrames ppEnum);
}

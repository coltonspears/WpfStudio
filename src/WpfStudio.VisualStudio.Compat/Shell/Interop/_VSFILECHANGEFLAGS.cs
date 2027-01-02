namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Which changes to a file matter.
/// </summary>
[Flags]
public enum _VSFILECHANGEFLAGS
{
    VSFILECHG_Attr = 1,
    VSFILECHG_Time = 2,
    VSFILECHG_Size = 4,
    VSFILECHG_Del = 8,
    VSFILECHG_Add = 16
}

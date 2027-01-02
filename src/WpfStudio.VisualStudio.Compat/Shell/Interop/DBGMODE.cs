namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What the debugger is doing.
/// </summary>
public enum DBGMODE
{
    DBGMODE_EncMask = -268435456,
    DBGMODE_Design = 0,
    DBGMODE_Break = 1,
    DBGMODE_Run = 2,
    DBGMODE_Enc = 268435456
}

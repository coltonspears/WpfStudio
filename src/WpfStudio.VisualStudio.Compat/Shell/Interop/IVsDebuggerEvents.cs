namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Told when the debugger starts, pauses or ends.
/// </summary>
public interface IVsDebuggerEvents
{
    /// <summary>
    /// Called when the debugger does something else.
    /// </summary>
    /// <param name="dbgmodeNew">What it does now.</param>
    int OnModeChange(DBGMODE dbgmodeNew);
}

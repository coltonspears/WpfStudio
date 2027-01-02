using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// Why programs are paused, in the words of the automation model.
/// </summary>
internal static class Reasons
{
    /// <summary>
    /// The model's word for a reason.
    /// </summary>
    /// <param name="reason">The reason, or null while nothing is paused.</param>
    public static dbgEventReason Of(PauseReason? reason) => reason switch
    {
        null                  => dbgEventReason.dbgEventReasonNone,
        PauseReason.Step      => dbgEventReason.dbgEventReasonStep,
        PauseReason.User      => dbgEventReason.dbgEventReasonUserBreak,
        PauseReason.Exception => dbgEventReason.dbgEventReasonExceptionThrown,
        _                     => dbgEventReason.dbgEventReasonBreakpoint
    };
}

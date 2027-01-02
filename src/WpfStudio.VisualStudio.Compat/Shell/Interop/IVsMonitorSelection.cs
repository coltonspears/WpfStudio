namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What is selected, and which states the IDE is in.
/// </summary>
public interface IVsMonitorSelection
{
    int GetCurrentSelection(out IntPtr ppHier, out uint pitemid, out IVsMultiItemSelect ppMIS, out IntPtr ppSC);

    int AdviseSelectionEvents(IVsSelectionEvents pSink, out uint pdwCookie);

    int UnadviseSelectionEvents(uint dwCookie);

    int GetCurrentElementValue(uint elementid, out object pvarValue);

    int GetCmdUIContextCookie(ref Guid rguidCmdUI, out uint pdwCmdUICookie);

    int IsCmdUIContextActive(uint dwCmdUICookie, out int pfActive);

    int SetCmdUIContext(uint dwCmdUICookie, int fActive);
}

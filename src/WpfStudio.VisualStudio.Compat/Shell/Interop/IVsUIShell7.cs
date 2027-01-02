namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the window: news about window frames.
/// </summary>
public interface IVsUIShell7
{
    uint AdviseWindowFrameEvents(IVsWindowFrameEvents eventSink);

    void UnadviseWindowFrameEvents(uint cookie);
}

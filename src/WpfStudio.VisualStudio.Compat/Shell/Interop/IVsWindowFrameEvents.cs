namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about window frames.
/// </summary>
public interface IVsWindowFrameEvents
{
    void OnFrameCreated(IVsWindowFrame frame);

    void OnFrameDestroyed(IVsWindowFrame frame);

    void OnFrameIsVisibleChanged(IVsWindowFrame frame, bool newIsVisible);

    void OnFrameIsOnScreenChanged(IVsWindowFrame frame, bool newIsOnScreen);

    void OnActiveFrameChanged(IVsWindowFrame oldFrame, IVsWindowFrame newFrame);
}

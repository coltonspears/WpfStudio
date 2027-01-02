namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The place where message bars show.
/// </summary>
public interface IVsInfoBarHost
{
    void AddInfoBar(IVsUIElement uiElement);

    void RemoveInfoBar(IVsUIElement uiElement);
}

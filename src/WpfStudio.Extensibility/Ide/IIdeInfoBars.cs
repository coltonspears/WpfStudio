using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The messages across the top of the window.
/// </summary>
public interface IIdeInfoBars
{
    /// <summary>
    /// Shows a message. Disposing the result takes it away again.
    /// </summary>
    IDisposable Show(InfoBarContribution infoBar);
}

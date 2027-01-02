using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Shows long jobs. In WpfStudio they show in the status bar, so they never cover the window.
/// </summary>
/// <param name="status">WpfStudio's status bar.</param>
public sealed class WaitDialogFactory(IIdeStatus status) : IVsThreadedWaitDialogFactory
{
    /// <inheritdoc/>
    public int CreateInstance(out IVsThreadedWaitDialog2 ppIVsThreadedWaitDialog)
    {
        ppIVsThreadedWaitDialog = new WaitDialog(status);

        return VSConstants.S_OK;
    }
}

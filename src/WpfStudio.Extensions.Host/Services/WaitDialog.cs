using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// A long job of an extension.
/// </summary>
/// <param name="status">WpfStudio's status bar.</param>
internal sealed class WaitDialog(IIdeStatus status) : IVsThreadedWaitDialog3
{
    private IIdeProgress? _job;

    /// <inheritdoc/>
    public int StartWaitDialog(string szWaitCaption, string szWaitMessage, string szProgressText, object varStatusBmpAnim, string szStatusBarText, int iDelayToShowDialog, bool fIsCancelable, bool fShowMarqueeProgress) =>
        Start(szWaitCaption, szWaitMessage);

    /// <inheritdoc/>
    public int StartWaitDialogWithPercentageProgress(string szWaitCaption, string szWaitMessage, string szProgressText, object varStatusBmpAnim, string szStatusBarText, bool fIsCancelable, int iDelayToShowDialog, int iTotalSteps, int iCurrentStep) =>
        Start(szWaitCaption, szWaitMessage);

    /// <inheritdoc/>
    public void StartWaitDialogWithCallback(string szWaitCaption, string szWaitMessage, string szProgressText, object varStatusBmpAnim, string szStatusBarText, bool fIsCancelable, int iDelayToShowDialog, bool fShowProgress, int iTotalSteps, int iCurrentStep, IVsThreadedWaitDialogCallback pCallback) =>
        Start(szWaitCaption, szWaitMessage);

    /// <inheritdoc/>
    public int EndWaitDialog(out int pfCanceled)
    {
        pfCanceled = 0;
        _job?.Dispose();
        _job = null;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int UpdateProgress(string szUpdatedWaitMessage, string szProgressText, string szStatusBarText, int iCurrentStep, int iTotalSteps, bool fDisableCancel, out bool pfCanceled)
    {
        pfCanceled = false;
        var text = new[] { szUpdatedWaitMessage, szProgressText }.FirstOrDefault(part => !string.IsNullOrEmpty(part)) ?? "";
        _job?.Report(text, iTotalSteps <= 0 ? null : Math.Clamp(iCurrentStep / (double)iTotalSteps, 0, 1));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int HasCanceled(out bool pfCanceled)
    {
        pfCanceled = false;

        return VSConstants.S_OK;
    }

    private int Start(string caption, string message)
    {
        _job?.Dispose();
        _job = status.Begin(string.IsNullOrEmpty(message) ? caption ?? "" : message);

        return VSConstants.S_OK;
    }
}

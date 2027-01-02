namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A window that shows a long job.
/// </summary>
public interface IVsThreadedWaitDialog2
{
    int StartWaitDialog(string szWaitCaption, string szWaitMessage, string szProgressText, object varStatusBmpAnim, string szStatusBarText, int iDelayToShowDialog, bool fIsCancelable, bool fShowMarqueeProgress);

    int StartWaitDialogWithPercentageProgress(string szWaitCaption, string szWaitMessage, string szProgressText, object varStatusBmpAnim, string szStatusBarText, bool fIsCancelable, int iDelayToShowDialog, int iTotalSteps, int iCurrentStep);

    int EndWaitDialog(out int pfCanceled);

    int UpdateProgress(string szUpdatedWaitMessage, string szProgressText, string szStatusBarText, int iCurrentStep, int iTotalSteps, bool fDisableCancel, out bool pfCanceled);

    int HasCanceled(out bool pfCanceled);
}

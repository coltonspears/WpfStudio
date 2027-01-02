namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Makes windows that show a long job.
/// </summary>
public interface IVsThreadedWaitDialogFactory
{
    int CreateInstance(out IVsThreadedWaitDialog2 ppIVsThreadedWaitDialog);
}

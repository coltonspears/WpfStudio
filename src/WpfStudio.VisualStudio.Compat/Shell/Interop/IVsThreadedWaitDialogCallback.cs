namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears that the user cancelled a long job.
/// </summary>
public interface IVsThreadedWaitDialogCallback
{
    void OnCanceled();
}

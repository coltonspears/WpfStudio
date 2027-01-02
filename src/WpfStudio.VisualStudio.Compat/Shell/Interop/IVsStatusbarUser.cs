namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Someone who writes to the status bar.
/// </summary>
public interface IVsStatusbarUser
{
    int SetInfo();
}

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Makes tool windows without holding up the window.
/// </summary>
public interface IVsAsyncToolWindowFactory
{
    string GetToolWindowTitle(Guid toolWindowType, uint id);
}

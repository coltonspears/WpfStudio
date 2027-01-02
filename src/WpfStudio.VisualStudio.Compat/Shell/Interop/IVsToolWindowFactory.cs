namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Makes tool windows when they are first needed.
/// </summary>
public interface IVsToolWindowFactory
{
    int CreateToolWindow(ref Guid rguidPersistenceSlot, uint dwToolWindowId);
}

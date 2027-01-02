namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the solution: saving and removing projects.
/// </summary>
public interface IVsSolution2
{
    int UpdateProjectFileLocation(IVsHierarchy pHierarchy);
}

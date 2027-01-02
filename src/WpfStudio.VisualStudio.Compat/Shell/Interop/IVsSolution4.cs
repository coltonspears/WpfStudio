namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the solution: loading projects.
/// </summary>
public interface IVsSolution4
{
    int ReloadProject(ref Guid guidProjectID);

    int UnloadProject(ref Guid guidProjectID, uint dwUnloadStatus);

    int EnsureSolutionIsLoaded(uint grfFlags);

    int EnsureProjectIsLoaded(ref Guid guidProject, uint grfFlags);
}

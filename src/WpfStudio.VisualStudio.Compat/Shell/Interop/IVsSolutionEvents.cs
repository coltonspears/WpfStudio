namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the solution and its projects.
/// </summary>
public interface IVsSolutionEvents
{
    int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded);

    int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel);

    int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved);

    int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy);

    int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel);

    int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy);

    int OnAfterOpenSolution(object pUnkReserved, int fNewSolution);

    int OnQueryCloseSolution(object pUnkReserved, ref int pfCancel);

    int OnBeforeCloseSolution(object pUnkReserved);

    int OnAfterCloseSolution(object pUnkReserved);
}

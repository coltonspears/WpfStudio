namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the solution, and about merged solutions.
/// </summary>
public interface IVsSolutionEvents2 : IVsSolutionEvents
{
    new int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded);

    new int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel);

    new int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved);

    new int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy);

    new int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel);

    new int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy);

    new int OnAfterOpenSolution(object pUnkReserved, int fNewSolution);

    new int OnQueryCloseSolution(object pUnkReserved, ref int pfCancel);

    new int OnBeforeCloseSolution(object pUnkReserved);

    new int OnAfterCloseSolution(object pUnkReserved);

    int OnAfterMergeSolution(object pUnkReserved);
}

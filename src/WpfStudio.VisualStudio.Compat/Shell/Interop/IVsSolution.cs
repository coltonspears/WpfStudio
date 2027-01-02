namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The solution and its projects.
/// </summary>
public interface IVsSolution
{
    int GetProjectEnum(uint grfEnumFlags, ref Guid rguidEnumOnlyThisType, out IEnumHierarchies ppenum);

    int OpenSolutionFile(uint grfOpenOpts, string pszFilename);

    int CreateProject(ref Guid rguidProjectType, string lpszMoniker, string lpszLocation, string lpszName, uint grfCreateFlags, ref Guid iidProject, out IntPtr ppProject);

    int GetSolutionInfo(out string pbstrSolutionDirectory, out string pbstrSolutionFile, out string pbstrUserOptsFile);

    int AdviseSolutionEvents(IVsSolutionEvents pSink, out uint pdwCookie);

    int UnadviseSolutionEvents(uint dwCookie);

    int SaveSolutionElement(uint grfSaveOpts, IVsHierarchy pHier, uint docCookie);

    int CloseSolutionElement(uint grfCloseOpts, IVsHierarchy pHier, uint docCookie);

    int GetProjectOfProjref(string pszProjref, out IVsHierarchy ppHierarchy, out string pbstrUpdatedProjref, VSUPDATEPROJREFREASON[] puprUpdateReason);

    int GetProjrefOfProject(IVsHierarchy pHierarchy, out string pbstrProjref);

    int GetProjectInfoOfProjref(string pszProjref, int propid, out object pvar);

    int GetProjectOfUniqueName(string pszUniqueName, out IVsHierarchy ppHierarchy);

    int GetUniqueNameOfProject(IVsHierarchy pHierarchy, out string pbstrUniqueName);

    int GetProjectOfGuid(ref Guid rguidProjectID, out IVsHierarchy ppHierarchy);

    int GetGuidOfProject(IVsHierarchy pHierarchy, out Guid pguidProjectID);

    int GetProperty(int propid, out object pvar);

    int SetProperty(int propid, object var);
}

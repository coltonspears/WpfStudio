using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Writes down what it hears about folders.
/// </summary>
internal sealed class FolderListener : IVsSolutionEvents, IVsSolutionEvents7
{
    /// <summary>
    /// What it has heard.
    /// </summary>
    public List<string> Seen { get; } = [];

    /// <inheritdoc/>
    public void OnAfterOpenFolder(string folderPath) => Seen.Add($"opened {folderPath}");

    /// <inheritdoc/>
    public void OnBeforeCloseFolder(string folderPath) => Seen.Add($"closing {folderPath}");

    /// <inheritdoc/>
    public void OnQueryCloseFolder(string folderPath, ref int pfCancel) => Seen.Add($"asked {folderPath}");

    /// <inheritdoc/>
    public void OnAfterCloseFolder(string folderPath) => Seen.Add($"closed {folderPath}");

    /// <inheritdoc/>
    public void OnAfterLoadAllDeferredProjects() => Seen.Add("loaded");

    /// <inheritdoc/>
    public int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnAfterOpenSolution(object pUnkReserved, int fNewSolution) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnQueryCloseSolution(object pUnkReserved, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeCloseSolution(object pUnkReserved) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnAfterCloseSolution(object pUnkReserved) => VSConstants.S_OK;
}

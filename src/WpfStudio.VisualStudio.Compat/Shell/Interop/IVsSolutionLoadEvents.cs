namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the loading of a solution.
/// </summary>
public interface IVsSolutionLoadEvents
{
    int OnBeforeOpenSolution(string pszSolutionFilename);

    int OnBeforeBackgroundSolutionLoadBegins();

    int OnQueryBackgroundLoadProjectBatch(out bool pfShouldDelayLoadToNextIdle);

    int OnBeforeLoadProjectBatch(bool fIsBackgroundIdleBatch);

    int OnAfterLoadProjectBatch(bool fIsBackgroundIdleBatch);

    int OnAfterBackgroundSolutionLoadComplete();
}

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// A solution is about to open.
/// </summary>
public class BeforeOpenSolutionEventArgs : EventArgs
{
    public BeforeOpenSolutionEventArgs(string solutionFilename)
    {
        SolutionFilename = solutionFilename;
    }

    public string SolutionFilename { get; }
}

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// A solution has opened.
/// </summary>
public class OpenSolutionEventArgs : EventArgs
{
    public OpenSolutionEventArgs(bool isNewSolution)
    {
        IsNewSolution = isNewSolution;
    }

    public bool IsNewSolution { get; }
}

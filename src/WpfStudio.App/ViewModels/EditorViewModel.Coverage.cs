using WpfStudio.Workspace.Coverage;

namespace WpfStudio.App.ViewModels;

/// <summary>Which of this file's lines the last coverage run reached, for the editor's coverage margin.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>Null when there is no coverage of this file, or it is not to be shown. Nothing in the editor looks at coverage then.</summary>
    public FileCoverage? Coverage { get; private set; }
    public event Action? CoverageChanged;

    public void ShowCoverage(FileCoverage? coverage)
    {
        if (ReferenceEquals(Coverage, coverage)) return;
        Coverage = coverage;
        CoverageChanged?.Invoke();
    }

    /// <summary>The first line of the next, or previous, stretch of code here that the run did not fully reach; null when there is none.</summary>
    public int? NextUncoveredLine(bool forward) => Coverage?.NextUncoveredBlock(State.CaretLine, forward);
}

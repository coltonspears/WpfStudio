namespace WpfStudio.Extensibility.Ide.Problems;

/// <summary>
/// The Problems pane. Every member is called on the UI thread.
/// </summary>
public interface IIdeProblems
{
    /// <summary>
    /// Every problem, also those of WpfStudio itself.
    /// </summary>
    IReadOnlyList<IdeProblem> All { get; }

    /// <summary>
    /// Replaces the problems of one source.
    /// </summary>
    /// <param name="source">Who found them.</param>
    /// <param name="problems">The problems. None takes the source's problems away.</param>
    void Set(string source, IReadOnlyList<IdeProblem> problems);

    /// <summary>
    /// Brings the pane to the front.
    /// </summary>
    void Show();

    /// <summary>
    /// Opens the place of a problem.
    /// </summary>
    /// <param name="problem">The problem.</param>
    Task GoToAsync(IdeProblem problem);
}

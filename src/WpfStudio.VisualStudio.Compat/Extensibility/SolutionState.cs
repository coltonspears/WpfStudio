namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What is known of the solution.
/// </summary>
public enum SolutionState
{
    NoSolution = 0,
    Exists = 1,
    FullyLoaded = 2,
    Empty = 3,
    SingleProject = 4,
    MultipleProject = 5,
    Building = 6
}

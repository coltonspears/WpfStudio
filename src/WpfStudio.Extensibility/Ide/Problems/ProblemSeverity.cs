namespace WpfStudio.Extensibility.Ide.Problems;

/// <summary>
/// How bad a problem is.
/// </summary>
public enum ProblemSeverity
{
    /// <summary>
    /// It stops a build.
    /// </summary>
    Error,

    /// <summary>
    /// It may be a mistake.
    /// </summary>
    Warning,

    /// <summary>
    /// It is worth knowing.
    /// </summary>
    Message
}

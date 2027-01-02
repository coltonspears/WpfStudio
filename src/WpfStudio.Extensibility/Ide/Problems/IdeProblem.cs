namespace WpfStudio.Extensibility.Ide.Problems;

/// <summary>
/// An entry of the Problems pane.
/// </summary>
/// <param name="Severity">How bad it is.</param>
/// <param name="Text">What is wrong.</param>
public sealed record IdeProblem(ProblemSeverity Severity, string Text)
{
    /// <summary>
    /// The rule that found it, such as CS0103. Empty when it has none.
    /// </summary>
    public string Code { get; init; } = "";

    /// <summary>
    /// The file, or null.
    /// </summary>
    public string? File { get; init; }

    /// <summary>
    /// The line, from 1. 0 when it isn't known.
    /// </summary>
    public int Line { get; init; }

    /// <summary>
    /// The column, from 1. 0 when it isn't known.
    /// </summary>
    public int Column { get; init; }

    /// <summary>
    /// Where in the text of an open file it begins. It only counts together with <see cref="Length"/>.
    /// </summary>
    public int Start { get; init; }

    /// <summary>
    /// How much of the text is underlined. 0 for nothing.
    /// </summary>
    public int Length { get; init; }

    /// <summary>
    /// The project's name, or null.
    /// </summary>
    public string? Project { get; init; }

    /// <summary>
    /// The page that explains it, or null.
    /// </summary>
    public string? HelpLink { get; init; }
}

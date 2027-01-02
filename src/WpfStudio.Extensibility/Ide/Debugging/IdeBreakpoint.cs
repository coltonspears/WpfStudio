namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// A breakpoint.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line, from 1.</param>
public sealed record IdeBreakpoint(string Path, int Line)
{
    /// <summary>
    /// Whether programs stop at it.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// The condition under which they do, or empty.
    /// </summary>
    public string Condition { get; init; } = "";

    /// <summary>
    /// The hits at which they do, such as <c>5</c>, <c>>=5</c> or <c>%5</c>, or empty for each.
    /// </summary>
    public string HitRule { get; init; } = "";

    /// <summary>
    /// How often it was reached in this session.
    /// </summary>
    public int Hits { get; init; }

    /// <summary>
    /// Whether the running program has code for it.
    /// </summary>
    public bool IsBound { get; init; }
}

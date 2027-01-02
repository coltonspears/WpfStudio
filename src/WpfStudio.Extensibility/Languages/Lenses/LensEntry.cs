namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// A row of the table about a declaration.
/// </summary>
/// <param name="Fields">A text for each column.</param>
/// <param name="Open">What a click does. Null for nothing.</param>
public sealed record LensEntry(IReadOnlyList<string> Fields, Action? Open)
{
    /// <summary>
    /// More about it, for the pointer.
    /// </summary>
    public string? ToolTip { get; init; }
}

namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// What an extension says above a declaration.
/// </summary>
/// <param name="Element">The declaration.</param>
/// <param name="Text">The text.</param>
/// <param name="DescribeAsync">Finds what shows after a click. Gives null when there is nothing.</param>
public sealed record ElementLens(CodeElement Element, string Text, Func<CancellationToken, Task<LensDetails?>> DescribeAsync)
{
    /// <summary>
    /// More about the text, for the pointer.
    /// </summary>
    public string? ToolTip { get; init; }
}

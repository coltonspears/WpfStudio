namespace WpfStudio.Contracts;

/// <summary>
/// A yes or no question whose buttons say what they do, so that it can be answered without reading it twice.
/// </summary>
public sealed record UserQuestion(string Title, string Message)
{
    /// <summary>
    /// What the button that agrees says.
    /// </summary>
    public string Yes { get; init; } = "Yes";

    /// <summary>
    /// What the button that declines says. Escape and closing the dialog decline too.
    /// </summary>
    public string No { get; init; } = "No";

    /// <summary>
    /// Whether agreeing loses something. Enter then declines, and the button that agrees is marked.
    /// </summary>
    public bool IsDestructive { get; init; }
}

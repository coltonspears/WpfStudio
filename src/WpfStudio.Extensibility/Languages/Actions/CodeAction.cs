namespace WpfStudio.Extensibility.Languages.Actions;

/// <summary>
/// A change of the code that the user can choose.
/// </summary>
/// <param name="Title">What it does.</param>
/// <param name="Kind">What it is for.</param>
/// <param name="RunAsync">Makes the change.</param>
public sealed record CodeAction(string Title, CodeActionKind Kind, Func<CancellationToken, Task> RunAsync)
{
    /// <summary>
    /// The variants to choose from. With any, the action itself does nothing.
    /// </summary>
    public IReadOnlyList<CodeAction> Variants { get; init; } = [];
}

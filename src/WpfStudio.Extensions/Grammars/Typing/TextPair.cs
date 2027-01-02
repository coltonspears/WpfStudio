namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Two texts that belong together, such as brackets.
/// </summary>
/// <param name="Open">The first.</param>
/// <param name="Close">The second.</param>
public sealed record TextPair(string Open, string Close)
{
    /// <summary>
    /// Where the second doesn't follow the first by itself: "string", "comment" or both.
    /// </summary>
    public IReadOnlyList<string> NotIn { get; init; } = [];
}

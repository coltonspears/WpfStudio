using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// How a language is typed: its comments, brackets and indents.
/// </summary>
public sealed record LanguageRules
{
    /// <summary>
    /// What a comment to the end of the line begins with. Null when there is none.
    /// </summary>
    public string? LineComment { get; init; }

    /// <summary>
    /// What a comment of any length begins and ends with. Null when there is none.
    /// </summary>
    public TextPair? BlockComment { get; init; }

    /// <summary>
    /// The brackets.
    /// </summary>
    public IReadOnlyList<TextPair> Brackets { get; init; } = [];

    /// <summary>
    /// What is closed by itself once it is typed, the longest first.
    /// </summary>
    public IReadOnlyList<TextPair> ClosingPairs { get; init; } = [];

    /// <summary>
    /// The characters before which something is closed by itself. Spaces and the end of the line are others.
    /// </summary>
    public string CloseBefore { get; init; } = ";:.,=}])>";

    /// <summary>
    /// What goes around the selection when it is typed.
    /// </summary>
    public IReadOnlyList<TextPair> SurroundingPairs { get; init; } = [];

    /// <summary>
    /// The lines after which the next ones begin further right. Null for none.
    /// </summary>
    public Regex? IncreaseIndent { get; init; }

    /// <summary>
    /// The lines that begin further left than the one before. Null for none.
    /// </summary>
    public Regex? DecreaseIndent { get; init; }

    /// <summary>
    /// The lines after which only the next one begins further right. Null for none.
    /// </summary>
    public Regex? IndentNextLine { get; init; }

    /// <summary>
    /// What Enter does at some places. The first that fits counts.
    /// </summary>
    public IReadOnlyList<EnterRule> EnterRules { get; init; } = [];
}

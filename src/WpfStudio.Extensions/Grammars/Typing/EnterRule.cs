using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// What Enter does at some places.
/// </summary>
/// <param name="Before">What is in the line before the caret.</param>
/// <param name="Indent">How far the new line begins from the left.</param>
public sealed record EnterRule(Regex Before, EnterIndent Indent)
{
    /// <summary>
    /// What is in the line after the caret. Null for anything.
    /// </summary>
    public Regex? After { get; init; }

    /// <summary>
    /// What is in the line above. Null for anything.
    /// </summary>
    public Regex? Previous { get; init; }

    /// <summary>
    /// What the new line begins with after its indentation.
    /// </summary>
    public string Append { get; init; } = "";

    /// <summary>
    /// How many characters the new line has less at its start.
    /// </summary>
    public int Remove { get; init; }
}

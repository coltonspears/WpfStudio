namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// How far a new line begins from the left.
/// </summary>
public enum EnterIndent
{
    /// <summary>
    /// As far as the line before.
    /// </summary>
    None,

    /// <summary>
    /// One step further.
    /// </summary>
    Indent,

    /// <summary>
    /// One step less.
    /// </summary>
    Outdent,

    /// <summary>
    /// One step further, and what was after the caret goes to a line of its own below.
    /// </summary>
    IndentOutdent
}

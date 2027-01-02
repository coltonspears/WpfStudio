namespace WpfStudio.Extensibility.Languages.Actions;

/// <summary>
/// What a change of the code is for.
/// </summary>
public enum CodeActionKind
{
    /// <summary>
    /// It does away with a problem.
    /// </summary>
    Fix,

    /// <summary>
    /// It writes the same in another way.
    /// </summary>
    Refactoring
}

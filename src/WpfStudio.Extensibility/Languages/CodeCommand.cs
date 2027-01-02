namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// A command of the editor that depends on the language.
/// </summary>
public enum CodeCommand
{
    /// <summary>
    /// Goes to where a symbol is declared.
    /// </summary>
    GoToDefinition,

    /// <summary>
    /// Lists where a symbol is used.
    /// </summary>
    FindReferences,

    /// <summary>
    /// Lays out the file.
    /// </summary>
    FormatDocument,

    /// <summary>
    /// Lays out what is selected.
    /// </summary>
    FormatSelection,

    /// <summary>
    /// Renames a symbol.
    /// </summary>
    Rename,

    /// <summary>
    /// Makes comments of the selected lines.
    /// </summary>
    Comment,

    /// <summary>
    /// Makes code of the selected comments.
    /// </summary>
    Uncomment,

    /// <summary>
    /// Lists what could be typed.
    /// </summary>
    Complete,

    /// <summary>
    /// Shows the parameters of the call.
    /// </summary>
    ShowParameters
}

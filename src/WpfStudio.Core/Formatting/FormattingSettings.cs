namespace WpfStudio.Core.Formatting;

/// <summary>What saving does to a file's layout.</summary>
public enum FormatOnSaveMode
{
    /// <summary>Saving writes the text as it is.</summary>
    Off,
    /// <summary>The whole file is formatted before it is written.</summary>
    WholeFile,
    /// <summary>Only the lines that differ from the text last saved or loaded are formatted, so diffs of old code stay small.</summary>
    ChangedLines,
}

/// <summary>
/// Format on save and the code cleanup profile. The defaults add no formatting to a save. Whitespace on save follows the
/// <c>.editorconfig</c> and the editor's trim and final-newline settings, never inside literals or preserved content
/// (see <see cref="WpfStudio.Core.Text.SaveWhitespace"/>), and a save converts no line breaks.
/// </summary>
public sealed record FormattingSettings
{
    public FormatOnSaveMode FormatOnSave { get; init; } = FormatOnSaveMode.Off;
    public bool FormatCSharpOnSave { get; init; } = true;
    public bool FormatXamlOnSave { get; init; } = true;
    /// <summary>Run the code cleanup profile when saving a C# or XAML file, before it is written.</summary>
    public bool CleanupOnSave { get; init; }
    /// <summary>The cleanup profile: each step the user ticked.</summary>
    public bool CleanupFormat { get; init; } = true;
    public bool CleanupSortUsings { get; init; } = true;
    public bool CleanupRemoveUnusedUsings { get; init; } = true;
    /// <summary>Applies the code-style rules an <c>.editorconfig</c> sets to suggestion, warning or error, and only those.</summary>
    public bool CleanupApplyCodeStyle { get; init; } = true;
    public bool CleanupTrimTrailingWhitespace { get; init; } = true;
    public bool CleanupFinalNewline { get; init; } = true;
}

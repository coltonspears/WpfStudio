namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// The names of what servers can do.
/// </summary>
internal static class Ability
{
    /// <summary>
    /// Knows what could be typed.
    /// </summary>
    public const string Completion = "completionProvider";

    /// <summary>
    /// Knows what to say about the code under the pointer.
    /// </summary>
    public const string Hover = "hoverProvider";

    /// <summary>
    /// Knows the parameters of calls.
    /// </summary>
    public const string Signatures = "signatureHelpProvider";

    /// <summary>
    /// Knows where symbols are declared.
    /// </summary>
    public const string Definition = "definitionProvider";

    /// <summary>
    /// Knows where symbols are used.
    /// </summary>
    public const string References = "referencesProvider";

    /// <summary>
    /// Lays out whole files.
    /// </summary>
    public const string Formatting = "documentFormattingProvider";

    /// <summary>
    /// Lays out parts of files.
    /// </summary>
    public const string RangeFormatting = "documentRangeFormattingProvider";

    /// <summary>
    /// Renames symbols.
    /// </summary>
    public const string Rename = "renameProvider";

    /// <summary>
    /// Knows how code could be corrected and changed.
    /// </summary>
    public const string Actions = "codeActionProvider";

    /// <summary>
    /// Knows what can be folded.
    /// </summary>
    public const string Folding = "foldingRangeProvider";
}

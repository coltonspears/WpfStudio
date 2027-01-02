namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// The change that an entry makes, which may leave the choice whether the rest of the word goes.
/// </summary>
/// <param name="NewText">What comes in.</param>
/// <param name="Range">What is replaced.</param>
/// <param name="Insert">What is replaced when the rest of the word stays.</param>
internal sealed record EntryEdit(string NewText, CodeRange? Range, CodeRange? Insert);

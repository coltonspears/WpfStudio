namespace WpfStudio.Extensions.Content;

/// <summary>
/// A file that says how a language is typed: its comments, brackets and indents.
/// </summary>
/// <param name="Language">The name of the grammar, such as "source.foo", or of the kind of text.</param>
/// <param name="File">The file.</param>
public sealed record LanguageFile(string Language, string File);

namespace WpfStudio.Extensions.Content;

/// <summary>
/// A folder with snippets.
/// </summary>
/// <param name="Language">The language they are for, such as "CSharp".</param>
/// <param name="Folder">The folder.</param>
public sealed record SnippetFolder(string Language, string Folder);

namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A folder of files that are data, such as snippets or grammars.
/// </summary>
/// <param name="Name">What the extension calls it.</param>
/// <param name="Scope">What it is for. For snippets, the language.</param>
/// <param name="Folder">The folder in the package.</param>
public sealed record FolderRegistration(string Name, string Scope, string Folder);

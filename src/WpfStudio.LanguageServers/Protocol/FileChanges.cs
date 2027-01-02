namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// The changes of a file.
/// </summary>
/// <param name="TextDocument">The file.</param>
/// <param name="Edits">The changes.</param>
internal sealed record FileChanges(VersionedFile? TextDocument, IReadOnlyList<TextEdit>? Edits);

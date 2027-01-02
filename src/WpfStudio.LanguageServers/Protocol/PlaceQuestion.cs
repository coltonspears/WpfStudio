namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A question about a place.
/// </summary>
/// <param name="TextDocument">The file.</param>
/// <param name="Position">The place.</param>
internal sealed record PlaceQuestion(FileReference TextDocument, CodePosition Position);

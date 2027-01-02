namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Names a file as it was at some time.
/// </summary>
/// <param name="Uri">Its address.</param>
/// <param name="Version">Which of the texts that the server was told is meant. Null or 0 when the server doesn't say.</param>
internal sealed record VersionedFile(string Uri, int? Version = null);

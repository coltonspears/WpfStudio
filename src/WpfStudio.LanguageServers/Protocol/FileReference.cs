namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Names a file.
/// </summary>
/// <param name="Uri">Its address.</param>
internal sealed record FileReference(string Uri);

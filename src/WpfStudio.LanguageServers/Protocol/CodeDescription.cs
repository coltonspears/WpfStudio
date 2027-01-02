namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Where more is said about a problem.
/// </summary>
/// <param name="Href">The page.</param>
internal sealed record CodeDescription(string? Href);

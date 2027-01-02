namespace WpfStudio.LanguageServers;

/// <summary>
/// How to talk to a server.
/// </summary>
/// <param name="Input">What it says.</param>
/// <param name="Output">What it hears.</param>
public sealed record ServerStreams(Stream Input, Stream Output);

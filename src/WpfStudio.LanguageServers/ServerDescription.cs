namespace WpfStudio.LanguageServers;

/// <summary>
/// What is known about a server.
/// </summary>
/// <param name="Name">Its name for the user.</param>
/// <param name="Owner">The id of the extension that brings it.</param>
public sealed record ServerDescription(string Name, string Owner)
{
    /// <summary>
    /// What the server is told at its start. Null for nothing.
    /// </summary>
    public object? Options { get; init; }

    /// <summary>
    /// The beginnings of the names of its settings, such as "foo" for "foo.size".
    /// </summary>
    public IReadOnlyList<string> Sections { get; init; } = [];

    /// <summary>
    /// The files with its settings as they are at first.
    /// </summary>
    public IReadOnlyList<string> SettingsFiles { get; init; } = [];

    /// <summary>
    /// Patterns for files whose changes it wants to hear of even while they aren't open, such as "**/*.py".
    /// </summary>
    public IReadOnlyList<string> WatchedFiles { get; init; } = [];

    /// <summary>
    /// What sees the messages on their way. Null when they go straight.
    /// </summary>
    public IMessageFilter? Filter { get; init; }

    /// <summary>
    /// What answers messages of the server's own. Null when there are none.
    /// </summary>
    public object? Target { get; init; }
}

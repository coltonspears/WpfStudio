namespace WpfStudio.Core.Agents.History;

/// <summary>
/// What a reader is asked for: the newest conversations held in <paramref name="Scope"/>, or in any folder without one.
/// </summary>
internal sealed record ConversationQuery(AgentFolderScope? Scope)
{
    /// <summary>
    /// The one conversation that is asked for, however old it is; null for the newest ones. A reader that can't tell whether
    /// it exists throws <see cref="IOException"/>, where a list just leaves out what can't be read.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Whether a file or folder of this name can hold what is asked for. Told by the name, so that the others aren't read.
    /// </summary>
    public bool CanBeIn(string name) => Id is null || name.Contains(Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the conversation is asked for.
    /// </summary>
    public bool Includes(AgentConversation conversation) =>
        (Id is null || conversation.Id == Id)
        && (Scope is null || Scope.Includes(conversation.Folder));
}

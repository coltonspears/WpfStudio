namespace WpfStudio.App.Features.Agents.Conversations.Messages;

/// <summary>
/// Asks the Agents pane to start a new session that goes on from a conversation in a file, such as one a colleague saved.
/// </summary>
public sealed record ContinueFileMessage(string Path);

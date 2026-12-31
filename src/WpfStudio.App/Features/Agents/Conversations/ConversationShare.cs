namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Where a conversation's Markdown goes.
/// </summary>
public enum ConversationShare
{
    /// <summary>
    /// Into an editor tab.
    /// </summary>
    Editor,

    /// <summary>
    /// Onto the clipboard.
    /// </summary>
    Clipboard,

    /// <summary>
    /// Into a file the user chooses.
    /// </summary>
    File
}

using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Agents.Conversations.Messages;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// An agent that can go on from a conversation, whichever agent held it.
/// </summary>
public sealed partial class ContinuationViewModel(AgentConversation conversation, CodingAgent agent, IMessenger messenger)
{
    /// <summary>
    /// The agent's name.
    /// </summary>
    public string Name => agent.Name;

    [RelayCommand]
    private void Continue() => messenger.Send(new ContinueConversationMessage(conversation, agent.Id));
}

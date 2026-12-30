using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Registers the history of agent conversations.
/// </summary>
public static class ConversationsEx
{
    /// <summary>
    /// Adds what lists, shares and remembers agent conversations.
    /// </summary>
    public static IServiceCollection AddAgentConversations(this IServiceCollection services)
    {
        services.AddSingleton<IAgentHistory>(_ => new AgentHistory(AgentHistoryFolders.OfUser()));
        services.AddSingleton<IConversationSharing, ConversationSharing>();
        services.AddSingleton<IAgentSessionMemory, AgentSessionMemory>();
        services.AddSingleton<ConversationsViewModel>();

        return services;
    }
}

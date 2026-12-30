using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using WpfStudio.Core;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Keeps the tabs in WpfStudio's data folder, one file per solution folder. It stores only which conversations were open;
/// what was said stays with the agents.
/// </summary>
internal sealed class AgentSessionMemory(IAgentHistory history, IOptions<StudioPaths> paths) : IAgentSessionMemory, IAsyncDisposable
{
    private readonly WorkspaceStateStore<SavedAgentSession> _store = new("agent-sessions", paths.Value.DataDirectory);
    private readonly ConcurrentDictionary<string, bool> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private Task _saving = Task.CompletedTask;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RememberedSession>> LoadAsync(string workspaceFolder, CancellationToken cancellationToken = default)
    {
        var remembered = new List<RememberedSession>();
        foreach (var tab in await _store.LoadAsync(workspaceFolder, cancellationToken))
        {
            var clue = new AgentConversationClue(tab.AgentId, tab.Folder, tab.Started)
            {
                ConversationId = tab.ConversationId,
                Taken = [.. remembered.Select(session => session.Conversation.Id)]
            };
            if (await history.FindAsync(clue, cancellationToken) is { } conversation)
            {
                remembered.Add(new RememberedSession(tab, conversation));
            }
        }

        _loaded[workspaceFolder] = true;

        return remembered;
    }

    /// <inheritdoc/>
    public Task SaveAsync(string workspaceFolder, IReadOnlyList<SavedAgentSession> tabs, CancellationToken cancellationToken = default)
    {
        if (!_loaded.ContainsKey(workspaceFolder))
        {
            return Task.CompletedTask;
        }

        _saving = _store.SaveAsync(workspaceFolder, tabs, cancellationToken);

        return _saving;
    }

    /// <inheritdoc/>
    public Task<AgentConversation?> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default) => history.FindAsync(clue, cancellationToken);

    /// <summary>
    /// Waits for the last tabs to be written.
    /// </summary>
    public async ValueTask DisposeAsync() => await _saving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}

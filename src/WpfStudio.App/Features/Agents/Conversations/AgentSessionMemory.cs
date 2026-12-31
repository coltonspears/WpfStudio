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

    // For each solution folder that was loaded, the tabs whose conversations could not be read. They are not shown, and stay
    // remembered: what is locked or offline now can be there again the next time.
    private readonly ConcurrentDictionary<string, IReadOnlyList<SavedAgentSession>> _unread = new(StringComparer.OrdinalIgnoreCase);
    private Task _saving = Task.CompletedTask;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RememberedSession>> LoadAsync(string workspaceFolder, CancellationToken cancellationToken = default)
    {
        var tabs = await _store.LoadAsync(workspaceFolder, cancellationToken);
        var remembered = new List<RememberedSession>();
        var unread = new List<SavedAgentSession>();
        foreach (var tab in tabs)
        {
            var match = await history.FindAsync(ClueTo(tab, tabs), cancellationToken);
            if (match.Conversation is { } conversation)
            {
                remembered.Add(new RememberedSession(tab, conversation));
            }
            else if (match.Problem is not null)
            {
                unread.Add(tab);
            }
        }

        _unread[workspaceFolder] = unread;

        return remembered;
    }

    /// <inheritdoc/>
    public Task SaveAsync(string workspaceFolder, IReadOnlyList<SavedAgentSession> tabs, CancellationToken cancellationToken = default)
    {
        if (!_unread.TryGetValue(workspaceFolder, out var unread))
        {
            return Task.CompletedTask;
        }

        _saving = _store.SaveAsync(workspaceFolder, [.. tabs, .. unread.Where(kept => tabs.All(tab => tab.Id != kept.Id))], cancellationToken);

        return _saving;
    }

    /// <inheritdoc/>
    public async Task<AgentConversation?> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default) =>
        (await history.FindAsync(clue, cancellationToken)).Conversation;

    /// <summary>
    /// Waits for the last tabs to be written.
    /// </summary>
    public async ValueTask DisposeAsync() => await _saving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private static AgentConversationClue ClueTo(SavedAgentSession tab, IReadOnlyList<SavedAgentSession> tabs)
    {
        var rivals = tabs.Where(other => other.Id != tab.Id
            && other.ConversationId is null
            && other.AgentId == tab.AgentId
            && AgentFolderScope.IsSame(other.Folder, tab.Folder));

        return new AgentConversationClue(tab.AgentId, tab.Folder, tab.Started)
        {
            ConversationId = tab.ConversationId,
            Taken = [.. tabs.Select(other => other.ConversationId).OfType<string>()],
            Rivals = [.. rivals.Select(other => new AgentRun(other.Started))]
        };
    }
}

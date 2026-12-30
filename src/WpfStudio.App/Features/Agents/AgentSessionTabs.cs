using System.Collections.ObjectModel;
using WpfStudio.App.Features.Agents.Conversations;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// The open tabs of the Agents pane. It finds out which conversation each one holds, and remembers them with their solution.
/// </summary>
internal sealed class AgentSessionTabs(IAgentSessionMemory memory, IUiDispatcher dispatcher)
{
    // Restored tabs of solutions that were closed. They are not shown, and still belong to what is remembered.
    private readonly List<AgentSessionViewModel> _setAside = [];

    /// <summary>
    /// How often a running session's conversation is looked for. An agent writes it down with the first prompt and names it later still.
    /// </summary>
    internal static TimeSpan ConversationInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The tabs, in the order they are shown.
    /// </summary>
    public ObservableCollection<AgentSessionViewModel> Sessions { get; } = [];

    /// <summary>
    /// The folder of the solution whose tabs are shown; null when none is open.
    /// </summary>
    public string? WorkspaceFolder { get; private set; }

    /// <summary>
    /// Takes away the restored tabs of the solution before. A tab that was never resumed has nothing to show without its
    /// solution, and comes back with it.
    /// </summary>
    public void Switch(string? workspaceFolder)
    {
        WorkspaceFolder = workspaceFolder;
        foreach (var session in Sessions.Where(session => session.IsRestored).ToList())
        {
            Sessions.Remove(session);
            _setAside.Add(session);
        }
    }

    /// <summary>
    /// The tabs remembered for a solution's folder whose conversations still exist.
    /// </summary>
    public Task<IReadOnlyList<RememberedSession>> LoadAsync(string workspaceFolder, CancellationToken cancellationToken = default) => memory.LoadAsync(workspaceFolder, cancellationToken);

    /// <summary>
    /// Brings back the tabs remembered for the open solution. Nothing is started.
    /// </summary>
    public void Restore(IReadOnlyList<RememberedSession> remembered, IReadOnlyList<CodingAgent> agents)
    {
        if (WorkspaceFolder is not { } folder)
        {
            return;
        }

        _setAside.RemoveAll(session => AgentFolderScope.IsSame(session.WorkspaceFolder, folder));
        foreach (var session in remembered.Where(session => Sessions.All(open => open.Id != session.Tab.Id)))
        {
            if (agents.FirstOrDefault(agent => agent.Id == session.Tab.AgentId) is { } agent)
            {
                Sessions.Add(AgentSessionViewModel.Restore(session, agent, folder));
            }
        }
    }

    /// <summary>
    /// Remembers the tabs that belong to a solution's folder.
    /// </summary>
    public Task RememberAsync(string? workspaceFolder)
    {
        if (workspaceFolder is null)
        {
            return Task.CompletedTask;
        }

        var tabs = Sessions
            .Concat(_setAside)
            .Where(session => AgentFolderScope.IsSame(session.WorkspaceFolder, workspaceFolder))
            .Select(session => session.ToSaved())
            .OfType<SavedAgentSession>()
            .ToList();

        return memory.SaveAsync(workspaceFolder, tabs);
    }

    /// <summary>
    /// Keeps the tab's conversation and title up to date until its program ends or another one is started in it.
    /// </summary>
    public async Task FollowAsync(AgentSessionViewModel session, IAgentProcess process, CancellationToken cancellationToken = default)
    {
        var generation = session.Generation;
        var hasEnded = false;
        while (!hasEnded)
        {
            await Task.WhenAny(process.Exited, Task.Delay(ConversationInterval, cancellationToken));
            if (cancellationToken.IsCancellationRequested || session.Generation != generation)
            {
                return;
            }

            // Looked at before the search: what the agent wrote last is there once it has ended.
            hasEnded = process.Exited.IsCompleted;
            var conversation = await memory.FindAsync(ClueTo(session), cancellationToken);
            var saving = Task.CompletedTask;
            await dispatcher.InvokeAsync(() =>
            {
                if (conversation is not null && !cancellationToken.IsCancellationRequested && session.Generation == generation && session.Recognize(conversation))
                {
                    saving = RememberAsync(session.WorkspaceFolder);
                }
            }, cancellationToken);
            await saving;
        }
    }

    private AgentConversationClue ClueTo(AgentSessionViewModel session) => new(session.Agent.Id, session.WorkingDirectory, session.Began)
    {
        ConversationId = session.ConversationId,
        Taken = [.. Sessions.Select(other => other.ConversationId).OfType<string>()]
    };
}

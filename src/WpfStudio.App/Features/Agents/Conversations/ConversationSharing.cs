using System.IO;
using System.Text;
using Microsoft.Extensions.Options;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// Writes conversations as Markdown. Its own files are in WpfStudio's data folder and never in the user's repository, where
/// they could be committed: a conversation can hold anything the user or a command printed.
/// </summary>
internal sealed class ConversationSharing(IAgentHistory history, IFileDialogService files, IClipboardService clipboard, IOptions<StudioPaths> paths) : IConversationSharing
{
    // About 50,000 tokens, which leaves every agent room to work.
    private const int LongestForAgent = 200_000;

    private static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    private readonly string _folder = Path.Combine(paths.Value.DataDirectory, "agent-conversations");

    /// <inheritdoc/>
    public async Task<string> WriteAsync(AgentConversation conversation, CancellationToken cancellationToken = default)
    {
        var markdown = await ToMarkdownAsync(conversation, int.MaxValue, cancellationToken);

        return await WriteAsync(conversation.Id, AgentTranscript.FileName(conversation), markdown, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<string> WriteForAgentAsync(AgentConversation conversation, CancellationToken cancellationToken = default)
    {
        var markdown = await ToMarkdownAsync(conversation, LongestForAgent, cancellationToken);

        return await WriteAsync(conversation.Id, "for-agent.md", markdown, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryCopyAsync(AgentConversation conversation, CancellationToken cancellationToken = default) =>
        clipboard.TrySetText(await ToMarkdownAsync(conversation, int.MaxValue, cancellationToken));

    /// <inheritdoc/>
    public async Task<string?> SaveAsync(AgentConversation conversation, CancellationToken cancellationToken = default)
    {
        if (await files.SaveFileAsync("Save the conversation", "Markdown (*.md)|*.md", AgentTranscript.FileName(conversation)) is not { } path)
        {
            return null;
        }

        var markdown = await ToMarkdownAsync(conversation, int.MaxValue, cancellationToken);
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(markdown), cancellationToken);

        return path;
    }

    /// <inheritdoc/>
    public Task<string?> ChooseFileAsync() => files.OpenFileAsync("Choose a saved conversation", "Conversations (*.md;*.txt;*.jsonl)|*.md;*.txt;*.jsonl|All files (*.*)|*.*");

    private async Task<string> ToMarkdownAsync(AgentConversation conversation, int longest, CancellationToken cancellationToken = default)
    {
        var messages = await history.ReadAsync(conversation, cancellationToken);
        var agent = AgentCatalog.BuiltIn.First(known => known.Id == conversation.AgentId);

        return AgentTranscript.ToMarkdown(conversation, agent.Name, messages, longest);
    }

    // A folder for each conversation: two of them can have the same title.
    private async Task<string> WriteAsync(string id, string name, string markdown, CancellationToken cancellationToken = default)
    {
        await Task.Run(DeleteOld, cancellationToken);
        var folder = Directory.CreateDirectory(Path.Combine(_folder, FolderName(id))).FullName;
        var path = Path.Combine(folder, name);
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(markdown), cancellationToken);

        return path;
    }

    // The id comes from another program's files, and could name a folder somewhere else.
    private static string FolderName(string id) => string.Concat(id.Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' ? letter : '_'));

    private void DeleteOld()
    {
        if (!Directory.Exists(_folder))
        {
            return;
        }

        var old = new DirectoryInfo(_folder)
            .EnumerateFiles("*.md", SearchOption.AllDirectories)
            .Where(file => file.LastWriteTimeUtc < DateTime.UtcNow - KeptFor);
        foreach (var file in old)
        {
            try
            {
                file.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // An editor or an agent has it open. The next conversation that is written tries again.
            }
        }
    }
}

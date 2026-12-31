using System.Text.Json;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.Core.Tests.Agents;

/// <summary>
/// A home folder with the files that coding agents keep in it, in the shapes seen in December 2026.
/// </summary>
internal sealed class AgentHome : IDisposable
{
    public AgentHome()
    {
        Path = Directory.CreateTempSubdirectory("wpfstudio-agents-").FullName;
        Shop = Directory.CreateDirectory(System.IO.Path.Combine(Path, "work", "Shop")).FullName;
        Directory.CreateDirectory(System.IO.Path.Combine(Shop, ".git"));
        History = new AgentHistory(AgentHistoryFolders.Below(Path));
    }

    public string Path { get; }

    /// <summary>
    /// The folder of a repository.
    /// </summary>
    public string Shop { get; }

    public AgentHistory History { get; }

    public string AddClaude(string id, string folder, params object[] lines)
    {
        var project = string.Concat(folder.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'));

        return Write(System.IO.Path.Combine(".claude", "projects", project, id + ".jsonl"), lines);
    }

    public string AddCodexFile(string id, params object[] lines) =>
        Write(System.IO.Path.Combine(".codex", "sessions", "2026", "12", "29", "rollout-2026-12-29T10-00-00-" + id + ".jsonl"), lines);

    public string AddCursorTranscript(string id, string project, params object[] lines) =>
        Write(System.IO.Path.Combine(".cursor", "projects", project, "agent-transcripts", id, id + ".jsonl"), lines);

    public void AddCursorNote(string id, string folder) =>
        Write(System.IO.Path.Combine(".cursor", "chats", "0f3a", id, "meta.json"), new { schemaVersion = 1, createdAtMs = 1798500000000, updatedAtMs = 1798503600000, cwd = folder });

    public string AddCopilot(string id, params object[] lines) =>
        Write(System.IO.Path.Combine(".copilot", "session-state", id, "events.jsonl"), lines);

    public string Write(string relativePath, params object[] lines)
    {
        var path = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? "");
        File.WriteAllLines(path, lines.Select(line => line as string ?? JsonSerializer.Serialize(line)));

        return path;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

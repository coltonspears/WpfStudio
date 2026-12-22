using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Agents;

/// <summary>What Settings › Agents keeps about coding agents, as saved in agents.json. It holds no secret.</summary>
public sealed record AgentSettings
{
    /// <summary>The agent a new session and a hand-over start when none is running.</summary>
    public string DefaultAgent { get; init; } = AgentCatalog.ClaudeCode;
    /// <summary>Whether a session is told about WpfStudio's MCP server while that server runs.</summary>
    public bool ConnectToTools { get; init; } = true;
    /// <summary>Changes to built-in agents, and the user's own agents.</summary>
    public List<AgentEntry> Agents { get; init; } = [];
}

/// <summary>
/// One saved agent. With the id of a built-in agent it changes that agent, and a null member keeps the built-in value;
/// with any other id it is the user's own agent and needs a name and a command.
/// </summary>
public sealed record AgentEntry
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public string? Command { get; init; }
    public string? Arguments { get; init; }
    public string? ToolArguments { get; init; }
}

/// <summary>What <see cref="AgentSettingsStore.ReadAsync"/> found. <paramref name="Problem"/> says why a file that exists could not be read; null when it was read or there is none.</summary>
public sealed record AgentSettingsRead(AgentSettings Settings, string? Problem);

/// <summary>
/// Reads and writes agents.json in WpfStudio's data folder. A file that cannot be read counts as no settings, and is
/// copied beside itself before the first save replaces it, so a hand edit with a mistake in it is never lost.
/// </summary>
public sealed class AgentSettingsStore(string directory)
{
    public const string FileName = "agents.json";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string _path = Path.Combine(directory, FileName);
    private volatile bool _keepCopy;

    /// <summary>Where the last save kept the file it could not read; null when it kept none.</summary>
    public string? Copy { get; private set; }

    public async Task<AgentSettings> LoadAsync(CancellationToken token = default) => (await ReadAsync(token).ConfigureAwait(false)).Settings;

    public async Task<AgentSettingsRead> ReadAsync(CancellationToken token = default)
    {
        string? problem;
        try
        {
            if (!File.Exists(_path))
            {
                _keepCopy = false;
                return new(new(), null);
            }
            var settings = JsonSerializer.Deserialize<AgentSettings>(await File.ReadAllTextAsync(_path, token).ConfigureAwait(false));
            if (settings is not null)
            {
                _keepCopy = false;
                return new(settings, null);
            }
            problem = "it holds no settings";
        }
        catch (JsonException exception)
        {
            problem = exception.Message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = exception.Message;
        }
        _keepCopy = true;
        return new(new(), problem);
    }

    public async Task SaveAsync(AgentSettings settings, CancellationToken token = default)
    {
        if (_keepCopy)
        {
            // A copy that cannot be made stops the save: the file stays as it is rather than be lost.
            if (File.Exists(_path)) Copy = KeepCopy();
            _keepCopy = false;
        }
        await AtomicFile.WriteAsync(_path, JsonSerializer.SerializeToUtf8Bytes(settings, Indented), token).ConfigureAwait(false);
    }

    /// <summary>agents.json.bak, or the first free agents.json.N.bak when an earlier copy with other content is there.</summary>
    private string KeepCopy()
    {
        var content = File.ReadAllBytes(_path);
        for (var number = 1; ; number++)
        {
            var copy = number == 1 ? _path + ".bak" : $"{_path}.{number}.bak";
            if (File.Exists(copy))
            {
                if (File.ReadAllBytes(copy).AsSpan().SequenceEqual(content)) return copy;
                continue;
            }
            File.Copy(_path, copy, overwrite: false);
            return copy;
        }
    }

    /// <summary>
    /// The file in which the chat pane that coding agents replaced kept its OpenRouter key, protected for the Windows
    /// account. Nothing reads it any more, and a key nothing uses should not stay on disk.
    /// </summary>
    public const string RetiredAssistantFile = "coltongpt.json";

    /// <summary>Deletes <see cref="RetiredAssistantFile"/> from <paramref name="directory"/>. True when there was one; a file that cannot be deleted now is tried again at the next start.</summary>
    public static bool DeleteRetiredFiles(string directory)
    {
        var path = Path.Combine(directory, RetiredAssistantFile);
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

namespace WpfStudio.Core.Agents;

/// <summary>How a coding agent's command line program learns where WpfStudio's MCP server is.</summary>
public enum AgentToolWiring
{
    /// <summary>Only the two environment variables, which a connected session of an agent of the user's own gets. What the program does with them is up to it.</summary>
    Environment,
    /// <summary>A JSON file in WpfStudio's data folder, named on the command line.</summary>
    ConfigFile,
    /// <summary>Arguments that carry the address and name the environment variable that holds the token.</summary>
    Arguments,
    /// <summary>One file in the user's profile that the program reads on its own. WpfStudio edits it only when asked.</summary>
    UserFile
}

/// <summary>How a coding agent expects a file to be named in its prompt.</summary>
public enum AgentFileNotation
{
    /// <summary>The path as text; the agent opens it with its own tools.</summary>
    Plain,
    /// <summary><c>@path</c>, which most agents attach to the prompt.</summary>
    At,
    /// <summary><c>@path#5-10</c>, which also carries the lines.</summary>
    AtWithLines
}

/// <summary>
/// One coding agent that runs in a terminal: what starts it, how it reaches WpfStudio's tools, how it names a file and
/// where to get it. The built-in ones are data in <see cref="AgentCatalog"/>; a user's own are made from <see cref="AgentEntry"/>.
/// </summary>
public sealed record CodingAgent
{
    /// <summary>
    /// What stands for a conversation's id in <see cref="ResumeArguments"/> and <see cref="BeginArguments"/>.
    /// </summary>
    public const string ConversationPlaceholder = "{conversation}";

    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>The program: a name looked up on PATH, or a full path.</summary>
    public required string Command { get; init; }
    /// <summary>Arguments of every session. May use the placeholders of <see cref="AgentCommandLine.Placeholders"/>.</summary>
    public string Arguments { get; init; } = "";
    /// <summary>Arguments added only to a session that is connected to WpfStudio's tools.</summary>
    public string ToolArguments { get; init; } = "";
    public AgentToolWiring Wiring { get; init; }
    public AgentFileNotation Files { get; init; }
    /// <summary>One command that installs the program, taken from its vendor's instructions. Empty when only <see cref="InstallUrl"/> is known.</summary>
    public string InstallCommand { get; init; } = "";
    public string InstallUrl { get; init; } = "";

    /// <summary>
    /// Arguments that continue an earlier conversation; empty when the program can't be told which one.
    /// </summary>
    public string ResumeArguments { get; init; } = "";

    /// <summary>
    /// Arguments that choose the id of a new conversation; empty when the program chooses it.
    /// </summary>
    public string BeginArguments { get; init; } = "";

    /// <summary>
    /// Whether an earlier conversation can be continued.
    /// </summary>
    public bool CanResume => ResumeArguments.Length > 0;

    /// <summary>Added by the user rather than known to WpfStudio.</summary>
    public bool IsCustom { get; init; }
}

/// <summary>The coding agents WpfStudio knows, and the user's own.</summary>
public static class AgentCatalog
{
    /// <summary>The environment variable that holds the MCP server's address in a connected session.</summary>
    public const string UrlVariable = "WPFSTUDIO_MCP_URL";
    /// <summary>The environment variable that holds the MCP server's token in a connected session.</summary>
    public const string TokenVariable = "WPFSTUDIO_MCP_TOKEN";
    /// <summary>The name WpfStudio's server has in every client's configuration. The same as <c>McpClientSetup.ServerName</c>.</summary>
    public const string ServerName = "wpfstudio";

    public const string ClaudeCode = "claude";
    public const string Codex = "codex";
    public const string Cursor = "cursor";
    /// <summary>
    /// The id of GitHub Copilot's terminal agent.
    /// </summary>
    public const string Copilot = "copilot";

    /// <summary>
    /// The id of opencode.
    /// </summary>
    public const string Opencode = "opencode";

    /// <summary>
    /// The agents offered without any set-up, in the order of the dropdown. Install commands are the vendors' own,
    /// as published on 2026-12-17; an agent whose instructions could not be read that day has only its address.
    /// </summary>
    public static IReadOnlyList<CodingAgent> BuiltIn { get; } =
    [
        new()
        {
            Id = ClaudeCode, Name = "Claude Code", Command = "claude",
            Wiring = AgentToolWiring.ConfigFile, ToolArguments = "--mcp-config {mcpConfigFile}", Files = AgentFileNotation.AtWithLines,
            ResumeArguments = "--resume " + CodingAgent.ConversationPlaceholder,
            BeginArguments = "--session-id " + CodingAgent.ConversationPlaceholder,
            InstallCommand = "winget install Anthropic.ClaudeCode", InstallUrl = "https://code.claude.com/docs/en/setup"
        },
        new()
        {
            Id = Codex, Name = "Codex", Command = "codex",
            // The token is named, not given: Codex reads it from the session's environment, so it never reaches a command line.
            Wiring = AgentToolWiring.Arguments,
            ToolArguments = $"-c mcp_servers.{ServerName}.url={{mcpUrl}} -c mcp_servers.{ServerName}.bearer_token_env_var={TokenVariable}",
            Files = AgentFileNotation.Plain,
            ResumeArguments = "resume " + CodingAgent.ConversationPlaceholder,
            InstallCommand = "npm install -g @openai/codex", InstallUrl = "https://github.com/openai/codex"
        },
        new()
        {
            Id = Cursor, Name = "Cursor", Command = "cursor-agent",
            Wiring = AgentToolWiring.UserFile, Files = AgentFileNotation.At,
            ResumeArguments = "--resume " + CodingAgent.ConversationPlaceholder,
            InstallUrl = "https://cursor.com/cli"
        },
        new()
        {
            Id = "gemini", Name = "Gemini", Command = "gemini",
            Files = AgentFileNotation.At,
            InstallCommand = "npm install -g @google/gemini-cli", InstallUrl = "https://github.com/google-gemini/gemini-cli"
        },
        new()
        {
            Id = Copilot, Name = "GitHub Copilot", Command = "copilot",
            Files = AgentFileNotation.At,
            ResumeArguments = "--resume " + CodingAgent.ConversationPlaceholder,
            InstallCommand = "winget install GitHub.Copilot", InstallUrl = "https://github.com/github/copilot-cli"
        },
        new()
        {
            Id = "aider", Name = "Aider", Command = "aider",
            Files = AgentFileNotation.Plain,
            InstallCommand = "powershell -ExecutionPolicy ByPass -c \"irm https://aider.chat/install.ps1 | iex\"", InstallUrl = "https://aider.chat/docs/install.html"
        },
        new()
        {
            Id = Opencode, Name = "opencode", Command = "opencode",
            Files = AgentFileNotation.At,
            ResumeArguments = "--session " + CodingAgent.ConversationPlaceholder,
            InstallCommand = "npm install -g @opencode/cli@latest", InstallUrl = "https://opencode.ai"
        }
    ];

    /// <summary>
    /// The built-in agents with the user's changes to them, then the user's own agents. An entry without a usable
    /// name or command is left out rather than shown as an agent that cannot start.
    /// </summary>
    public static IReadOnlyList<CodingAgent> Resolve(AgentSettings settings)
    {
        var entries = settings.Agents ?? [];
        var agents = new List<CodingAgent>(BuiltIn.Count + entries.Count);
        foreach (var known in BuiltIn)
        {
            var changed = entries.FirstOrDefault(entry => Same(entry.Id, known.Id));
            agents.Add(changed is null ? known : known with
            {
                Command = Text(changed.Command) is { Length: > 0 } command ? command : known.Command,
                Arguments = changed.Arguments?.Trim() ?? known.Arguments,
                ToolArguments = changed.ToolArguments?.Trim() ?? known.ToolArguments
            });
        }
        foreach (var entry in entries)
        {
            if (Text(entry.Id) is not { Length: > 0 } id || agents.Any(agent => Same(agent.Id, id))) continue;
            if (Text(entry.Name) is not { Length: > 0 } name || Text(entry.Command) is not { Length: > 0 } command) continue;
            agents.Add(new() { Id = id, Name = name, Command = command, Arguments = Text(entry.Arguments), ToolArguments = Text(entry.ToolArguments), IsCustom = true });
        }
        return agents;
    }

    /// <summary>The agent the settings name as the default, or the first one when that agent is gone.</summary>
    public static CodingAgent Default(IReadOnlyList<CodingAgent> agents, AgentSettings settings) =>
        agents.FirstOrDefault(agent => Same(agent.Id, settings.DefaultAgent)) ?? agents[0];

    public static bool IsBuiltIn(string? id) => BuiltIn.Any(agent => Same(agent.Id, id));

    private static bool Same(string? left, string? right) => string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Text(string? value) => value?.Trim() ?? "";
}

using System.Text;
using WpfStudio.Core.Net;
using WpfStudio.Core.Tasks;

namespace WpfStudio.Core.Agents;

/// <summary>Where a program is looked for: the folders in order, the extensions Windows can start, and a file check a test can replace.</summary>
public sealed record AgentSearchPath(IReadOnlyList<string> Directories, Func<string, bool> FileExists)
{
    /// <summary>
    /// What a pseudoconsole can start: programs directly, batch files through cmd.exe. PATHEXT also lists script
    /// types such as .js, which would open in the script host instead of a terminal, so it is not used.
    /// </summary>
    public static IReadOnlyList<string> Extensions { get; } = [".exe", ".com", ".cmd", ".bat"];

    /// <summary>
    /// PATH as this process has it, then the folders installers of command line tools put them in. Those are searched
    /// too because PATH is read when WpfStudio starts, so a tool installed since then is not on it yet.
    /// </summary>
    public static AgentSearchPath Current()
    {
        var directories = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? directory)
        {
            directory = directory?.Trim().Trim('"');
            if (directory is { Length: > 0 } && seen.Add(Path.TrimEndingDirectorySeparator(directory))) directories.Add(directory);
        }
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) Add(directory);
        string Folder(Environment.SpecialFolder folder, params string[] below) =>
            Environment.GetFolderPath(folder) is { Length: > 0 } root ? Path.Combine([root, .. below]) : "";
        Add(Folder(Environment.SpecialFolder.UserProfile, ".local", "bin"));
        Add(Folder(Environment.SpecialFolder.ApplicationData, "npm"));
        Add(Folder(Environment.SpecialFolder.LocalApplicationData, "Microsoft", "WinGet", "Links"));
        return new(directories, File.Exists);
    }
}

/// <summary>Finds the file a command stands for, the way a command prompt would.</summary>
public static class AgentLocator
{
    /// <summary>The full path of <paramref name="command"/>, or null when there is no such program. A bare name is searched for; a path must be a full one.</summary>
    public static string? Find(string? command, AgentSearchPath search)
    {
        command = command?.Trim().Trim('"').Trim() ?? "";
        if (command.Length == 0 || command.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        var names = Candidates(command);
        if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
            // A relative path would depend on the folder the session happens to start in.
            return Path.IsPathFullyQualified(command) ? names.FirstOrDefault(search.FileExists) : null;
        foreach (var directory in search.Directories)
            foreach (var name in names)
            {
                string candidate;
                try
                {
                    candidate = Path.Combine(directory, name);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (search.FileExists(candidate)) return candidate;
            }
        return null;
    }

    /// <summary>
    /// The name as typed when it ends in an extension Windows can start, otherwise with each of those in turn. npm
    /// installs an extensionless shell script and a .ps1 next to its .cmd; neither starts in a pseudoconsole, so neither is found.
    /// </summary>
    private static string[] Candidates(string command) =>
        AgentSearchPath.Extensions.Contains(Path.GetExtension(command), StringComparer.OrdinalIgnoreCase)
            ? [command]
            : [.. AgentSearchPath.Extensions.Select(extension => command + extension)];
}

/// <summary>What a connected session is told about WpfStudio's MCP server. The token only ever travels in the session's environment or in <see cref="ConfigFile"/>.</summary>
public sealed record AgentConnection(string Url, string Token, string ConfigFile);

/// <summary>An agent session ready for a pseudoconsole. <see cref="NeedsConfigFile"/> says the arguments name the connection's file, which must exist before the program starts.</summary>
public sealed record AgentLaunch(string Executable, string Arguments, string WorkingDirectory, IReadOnlyDictionary<string, string> Environment, string DisplayCommand, bool NeedsConfigFile);

/// <summary>Turns an agent and where it runs into the command line Windows starts.</summary>
public static class AgentCommandLine
{
    public const string UrlPlaceholder = "mcpUrl";
    public const string ConfigFilePlaceholder = "mcpConfigFile";
    public const string WorkspacePlaceholder = "workspaceFolder";
    public const string HomePlaceholder = "userHome";

    /// <summary>
    /// What an agent's arguments may contain in braces. There is no placeholder for the token on purpose: a command
    /// line can be read by every program of the same user, and it stays in the terminal's title and in crash reports.
    /// </summary>
    public static IReadOnlyList<string> Placeholders { get; } = [UrlPlaceholder, ConfigFilePlaceholder, WorkspacePlaceholder, HomePlaceholder];

    /// <param name="program">The agent's program as <see cref="AgentLocator"/> found it.</param>
    /// <param name="connection">WpfStudio's MCP server, or null for a session that is not connected to it.</param>
    /// <param name="commandProcessor">cmd.exe, which runs the batch files that npm installs in place of programs.</param>
    /// <param name="proxy">HTTP_PROXY, HTTPS_PROXY and NO_PROXY from Settings › Network, or null to leave the session WpfStudio's own.</param>
    public static AgentLaunch Create(CodingAgent agent, string program, string workingDirectory, AgentConnection? connection, string commandProcessor, string userHome,
        IReadOnlyDictionary<string, string>? proxy = null)
    {
        var batch = IsBatchFile(program);
        var template = connection is null || agent.ToolArguments.Trim().Length == 0 ? agent.Arguments.Trim() : (agent.Arguments.Trim() + " " + agent.ToolArguments.Trim()).Trim();
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [UrlPlaceholder] = connection?.Url ?? "",
            [ConfigFilePlaceholder] = connection?.ConfigFile ?? "",
            [WorkspacePlaceholder] = Path.TrimEndingDirectorySeparator(workingDirectory),
            [HomePlaceholder] = Path.TrimEndingDirectorySeparator(userHome)
        };
        var arguments = Expand(template, values, batch).Trim();
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (proxy is { Count: > 0 })
        {
            // The server is on this computer: through a proxy elsewhere it cannot be reached, and the proxy would see its token.
            if (connection is not null && Uri.TryCreate(connection.Url, UriKind.Absolute, out var server)) proxy = ProxyEnvironment.WithDirectHost(proxy, server.IdnHost);
            foreach (var (name, value) in proxy) environment[name] = value;
        }
        // Set after the proxy, so the server's own variables win a clash.
        if (connection is not null && ReadsVariables(agent))
        {
            environment[AgentCatalog.UrlVariable] = connection.Url;
            environment[AgentCatalog.TokenVariable] = connection.Token;
        }
        var display = (Path.GetFileNameWithoutExtension(program) + " " + arguments).Trim();
        var needsFile = connection is not null && template.Contains("{" + ConfigFilePlaceholder + "}", StringComparison.Ordinal);
        // cmd /s /c drops the outer quotes and runs the rest as typed, so the line inside them is not escaped again.
        return batch
            ? new(commandProcessor, "/d /s /c \"" + (Quote(program, always: true) + " " + arguments).Trim() + "\"", workingDirectory, environment, display, needsFile)
            : new(program, arguments, workingDirectory, environment, display, needsFile);
    }

    /// <summary>
    /// Whether a connected session of <paramref name="agent"/> is given <see cref="AgentCatalog.UrlVariable"/> and
    /// <see cref="AgentCatalog.TokenVariable"/>. Every program the agent starts inherits them, build scripts and package
    /// installs included, so only an agent that reads them gets them: Codex, whose arguments name the token's variable;
    /// an agent of the user's own, whose program may read them without saying so; and any agent whose program or arguments
    /// name either one. Claude Code reads its file and Cursor its own configuration, so they do not get them.
    /// </summary>
    public static bool ReadsVariables(CodingAgent agent) =>
        agent.IsCustom || agent.Wiring == AgentToolWiring.Arguments
        || ((string[])[agent.Command, agent.Arguments, agent.ToolArguments]).Any(text =>
            text.Contains(AgentCatalog.TokenVariable, StringComparison.OrdinalIgnoreCase) || text.Contains(AgentCatalog.UrlVariable, StringComparison.OrdinalIgnoreCase));

    /// <summary>A .cmd or .bat file, which CreateProcess does not start in a pseudoconsole on its own.</summary>
    public static bool IsBatchFile(string program) => Path.GetExtension(program).ToLowerInvariant() is ".cmd" or ".bat";

    /// <summary>
    /// Replaces the known <c>{placeholders}</c>. A value is quoted where it needs it, unless the arguments already
    /// put the placeholder in quotes; braces around any other word are left as typed, since arguments may hold JSON.
    /// </summary>
    public static string Expand(string template, IReadOnlyDictionary<string, string> values, bool forCommandProcessor)
    {
        if (!template.Contains('{', StringComparison.Ordinal)) return template;
        var text = new StringBuilder(template.Length + 64);
        var quoted = false;
        var backslashes = 0;
        for (var index = 0; index < template.Length; index++)
        {
            var c = template[index];
            if (c == '{' && template.IndexOf('}', index + 1) is > 0 and var end && values.TryGetValue(template[(index + 1)..end], out var value))
            {
                text.Append(quoted ? value : Quote(value, always: false, forCommandProcessor));
                index = end;
                backslashes = 0;
                continue;
            }
            // A quote after an odd number of backslashes is a literal one, as CommandLineToArgvW reads it.
            if (c == '"' && backslashes % 2 == 0) quoted = !quoted;
            backslashes = c == '\\' ? backslashes + 1 : 0;
            text.Append(c);
        }
        return text.ToString();
    }

    private static readonly System.Buffers.SearchValues<char> CommandProcessorOperators = System.Buffers.SearchValues.Create("&|<>^()");

    private static string Quote(string value, bool always, bool forCommandProcessor = false)
    {
        if (value.Length == 0 && !always) return "";
        if (value.Any(c => char.IsWhiteSpace(c) || c == '"')) return TaskCommandLine.QuoteForWindows(value);
        if (!always && !(forCommandProcessor && value.AsSpan().IndexOfAny(CommandProcessorOperators) >= 0)) return value;
        // Backslashes before the closing quote are doubled, or the last one would turn that quote into a literal one.
        var trailing = value.Length - value.AsSpan().TrimEnd('\\').Length;
        return "\"" + value + new string('\\', trailing) + "\"";
    }
}

/// <summary>
/// Names of the connection files Claude Code reads, one per WpfStudio process, so that two windows never rewrite or
/// delete the file the other's agent is about to read.
/// </summary>
public static class AgentConnectionFileName
{
    /// <summary>The one shared name used before there was a file per process. Deleted at start.</summary>
    public const string Shared = "agent-mcp.json";
    private const string Prefix = "agent-mcp-", Suffix = ".json";

    public static string For(int processId) => Prefix + processId.ToString(System.Globalization.CultureInfo.InvariantCulture) + Suffix;

    /// <summary>
    /// The files among <paramref name="fileNames"/> to delete when a process starts: the shared one, this process's own
    /// (its number was used by a WpfStudio that crashed), and those of processes that no longer run. A running process's file is kept.
    /// </summary>
    public static IEnumerable<string> Leftovers(IEnumerable<string> fileNames, int currentProcessId, Func<int, bool> isRunning)
    {
        foreach (var name in fileNames)
        {
            if (string.Equals(name, Shared, StringComparison.OrdinalIgnoreCase))
            {
                yield return name;
                continue;
            }
            if (!name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(name.AsSpan(Prefix.Length, name.Length - Prefix.Length - Suffix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)) continue;
            if (id == currentProcessId || !isRunning(id)) yield return name;
        }
    }
}

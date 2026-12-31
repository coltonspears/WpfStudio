namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The folders in which the coding agents keep their conversations.
/// </summary>
public sealed record AgentHistoryFolders(string Claude, string Codex, string Cursor, string Copilot, string Opencode)
{
    /// <summary>
    /// The folders below a home folder, where the agents put them unless told otherwise.
    /// </summary>
    public static AgentHistoryFolders Below(string home) => new(
        Path.Combine(home, ".claude"),
        Path.Combine(home, ".codex"),
        Path.Combine(home, ".cursor"),
        Path.Combine(home, ".copilot"),
        Path.Combine(home, ".local", "share", "opencode"));

    /// <summary>
    /// The folders of the current user, with the two that can be moved by an environment variable where that variable says.
    /// </summary>
    public static AgentHistoryFolders OfUser()
    {
        var folders = Below(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        return folders with
        {
            Claude = Moved("CLAUDE_CONFIG_DIR", folders.Claude),
            Codex = Moved("CODEX_HOME", folders.Codex)
        };
    }

    private static string Moved(string variable, string folder) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } other && Path.IsPathFullyQualified(other) ? other : folder;
}

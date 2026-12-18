namespace WpfStudio.Core.Tasks;

/// <summary>
/// What the New task form offers in its command and environment variable name boxes: well-known values first, then the
/// ones this workspace's tasks already use. Anything else can still be typed.
/// </summary>
public static class TaskFieldChoices
{
    /// <summary>The most values taken from existing tasks, so a large tasks file does not make a long dropdown.</summary>
    public const int MaxUsed = 30;

    public static IReadOnlyList<string> WellKnownCommands { get; } = ["dotnet", "msbuild", "pwsh", "cmd", "npm"];

    public static IReadOnlyList<string> WellKnownVariables { get; } =
    [
        "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "ASPNETCORE_URLS", "DOTNET_ROOT", "DOTNET_CLI_TELEMETRY_OPTOUT",
        "DOTNET_NOLOGO", "NUGET_PACKAGES", "MSBUILDDISABLENODEREUSE", "Configuration", "PATH",
    ];

    /// <summary>The well-known commands, then each command the tasks run, as written, in file order and without repeats.</summary>
    public static IReadOnlyList<string> Commands(IEnumerable<StudioTask> tasks) =>
        Merge(WellKnownCommands, tasks.Select(task => task.Command.Trim()));

    /// <summary>The well-known variable names, then the names the tasks set.</summary>
    public static IReadOnlyList<string> VariableNames(IEnumerable<StudioTask> tasks) =>
        Merge(WellKnownVariables, tasks.SelectMany(task => task.Environment.Keys).Select(name => name.Trim()));

    private static List<string> Merge(IReadOnlyList<string> known, IEnumerable<string> used)
    {
        var seen = new HashSet<string>(known, StringComparer.OrdinalIgnoreCase);
        var choices = new List<string>(known);
        var added = 0;
        foreach (var value in used)
        {
            if (added == MaxUsed) break;
            if (value.Length == 0 || value.Contains('\n', StringComparison.Ordinal) || !seen.Add(value)) continue;
            choices.Add(value);
            added++;
        }
        return choices;
    }
}

namespace WpfStudio.Core.Inputs;

/// <summary>The SQL Server names the connection form offers beside free text.</summary>
public static class SqlServerChoices
{
    /// <summary>The LocalDB instance Visual Studio and the .NET templates use.</summary>
    public const string DefaultLocalDb = @"(localdb)\MSSQLLocalDB";

    /// <summary>The most LocalDB instances listed; more is a sign the output was not a list of names.</summary>
    public const int MaximumLocalDbInstances = 50;

    /// <summary>
    /// The servers of saved connections first, as they are the ones used before, then the usual local servers, then each
    /// LocalDB instance; each name once, ignoring case as SQL Server's names do.
    /// </summary>
    public static IReadOnlyList<string> Servers(IEnumerable<string?> savedServers, IEnumerable<string> localDbInstances)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var servers = new List<string>();
        void Add(string? server)
        {
            if (server?.Trim() is { Length: > 0 } name && seen.Add(name)) servers.Add(name);
        }
        foreach (string? server in savedServers) Add(server);
        Add("localhost");
        Add(@".\SQLEXPRESS");
        Add(DefaultLocalDb);
        foreach (string instance in localDbInstances) Add(@"(localdb)\" + instance);
        return servers;
    }

    /// <summary>
    /// The instance names <c>SqlLocalDB info</c> prints, one per line. Anything that cannot be an instance name, such as a
    /// message, is left out rather than offered as a server.
    /// </summary>
    public static IReadOnlyList<string> ParseLocalDbInfo(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return [];
        return [.. output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length is > 0 and <= 128 && line.IndexOfAny([' ', '\t', '\\', '/', ':', '"', '(', ')', '.']) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumLocalDbInstances)];
    }
}

using System.Security.Cryptography;

namespace WpfStudio.Mcp;

/// <summary>What a tool does to the machine it runs on. The user grants each level separately.</summary>
public enum McpAccess
{
    /// <summary>Reads what the IDE already holds: open traces, recordings, the workspace.</summary>
    Read = 0,
    /// <summary>Changes what the IDE is doing: starts and stops recordings of running processes, opens and closes traces, moves the UI.</summary>
    Control = 1,
    /// <summary>Builds the solution and runs its tests. That runs the user's own code and build scripts, and nothing else.</summary>
    Build = 2,
    /// <summary>Starts a program. That is running code as the user.</summary>
    Launch = 3,
}

/// <summary>How the server listens and what it lets a client do.</summary>
public sealed record StudioMcpOptions
{
    /// <summary>A fixed port, because a client is configured once with the server's address.</summary>
    public const int DefaultPort = 47631;
    public const string EndpointPath = "/mcp";

    public int Port { get; init; } = DefaultPort;
    /// <summary>The secret every request carries as a bearer token.</summary>
    public required string Token { get; init; }
    /// <summary>The application's version, reported to clients.</summary>
    public string Version { get; init; } = "0.0.0";
    public bool AllowControl { get; init; } = true;
    /// <summary>Off unless the user turned it on: a build runs the solution's build scripts, and a test run its tests.</summary>
    public bool AllowBuild { get; init; }
    /// <summary>Off unless the user turned it on: an agent that can start programs can run anything the user can.</summary>
    public bool AllowLaunch { get; init; }
    /// <summary>
    /// Off unless the user turned it on: whether a tool may write the editor's unsaved text to disk, which replaces what was
    /// saved before. Without it, tools that need saved files refuse while a document has unsaved edits, and name them.
    /// </summary>
    public bool AllowSaveDocuments { get; init; }
    /// <summary>Where recordings and exports are written. Tools write nowhere else.</summary>
    public required string TraceDirectory { get; init; }

    public bool Allows(McpAccess access) => access switch
    {
        McpAccess.Read => true,
        McpAccess.Control => AllowControl,
        McpAccess.Build => AllowControl && AllowBuild,
        McpAccess.Launch => AllowControl && AllowLaunch,
        _ => false,
    };

    /// <summary>The address a client on this machine connects to. An IP literal, so no name resolution stands between the client and the loopback interface.</summary>
    public Uri Endpoint => new($"http://127.0.0.1:{Port}{EndpointPath}");

    /// <summary>256 random bits, in the URL-safe alphabet so the token survives being pasted into a command line or a JSON file.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

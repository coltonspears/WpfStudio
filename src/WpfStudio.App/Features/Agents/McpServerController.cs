using System.IO;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfStudio.Core;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// Owns the MCP server for the application's lifetime: starts it when Settings › Agents says so, restarts it when a
/// setting it was started with changes, and reports why it is not running. Every change goes through one gate, so a
/// burst of setting changes ends with the server matching the last of them.
/// </summary>
public sealed class McpServerController(McpSettingsStore store, IEnumerable<IMcpToolProvider> providers, McpActivityLog activity, ILoggerFactory logging, IOptions<StudioPaths> paths) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IMcpToolProvider[] _providers = [.. providers];
    private readonly ILogger _logger = logging.CreateLogger<McpServerController>();
    private StudioMcpServer? _server;
    private bool _loaded, _tokenSaved, _disposed;

    public McpConfiguration Configuration { get; private set; } = new();
    /// <summary>The bearer token clients send. Empty until <see cref="InitializeAsync"/> has run.</summary>
    public string Token { get; private set; } = "";
    public bool IsRunning => _server is not null;

    /// <summary>
    /// Whether the application is closing, after which nothing can be changed any more.
    /// </summary>
    public bool IsDisposed => _disposed;

    /// <summary>
    /// Goes up each time the providers have other tools than before.
    /// </summary>
    public int ToolsVersion { get; private set; }

    /// <summary>Why the server is not running although it is enabled, in words for the settings page.</summary>
    public string? Error { get; private set; }
    /// <summary>The saved token could not be unlocked, so a new one was made: every client has to be given it.</summary>
    public bool TokenWasReplaced { get; private set; }
    public Uri Endpoint => new($"http://127.0.0.1:{Configuration.Port}{StudioMcpOptions.EndpointPath}");
    public IReadOnlyList<string> ToolNames => _server?.ToolNames ?? [];
    public IReadOnlyList<IMcpToolProvider> Providers => _providers;
    public McpActivityLog Activity => activity;
    /// <summary>Where recordings and exports go; the performance workbench records into the same folder.</summary>
    public string TraceDirectory => Path.Combine(paths.Value.DataDirectory, "traces");
    /// <summary>Raised on the thread that made the change, after the server started, stopped or failed to start.</summary>
    public event Action? Changed;

    /// <summary>Reads the saved settings and starts the server if it was left on. Safe to call more than once.</summary>
    public Task InitializeAsync(CancellationToken token = default) => ChangeAsync(async () =>
    {
        if (_loaded) return;
        var configuration = await store.LoadAsync(token);
        var saved = McpSettingsStore.ReadToken(configuration);
        TokenWasReplaced = saved is null && configuration.ProtectedToken is not null;
        Token = saved ?? StudioMcpOptions.NewToken();
        Configuration = configuration with { Port = ValidPort(configuration.Port) ? configuration.Port : StudioMcpOptions.DefaultPort };
        _tokenSaved = saved is not null;
        // A token nobody has seen yet is written only once it is needed: when the server starts with it, or when it is shown or copied.
        if (saved is null && (configuration.Enabled || configuration.ProtectedToken is not null)) await SaveAsync(token);
        _loaded = true;
        await RestartAsync(token);
    }, token);

    /// <summary>Saves the settings and brings the server in line with them.</summary>
    public Task ApplyAsync(Func<McpConfiguration, McpConfiguration> change, CancellationToken token = default) => ChangeAsync(async () =>
    {
        var next = change(Configuration);
        if (!ValidPort(next.Port)) throw new ArgumentException("Choose a port between 1024 and 65535.");
        if (next == Configuration && (IsRunning == next.Enabled) && Error is null) return;
        Configuration = next;
        await SaveAsync(token);
        await RestartAsync(token);
    }, token);

    /// <summary>
    /// Takes over the tools that the providers have now. Clients that are connected have to connect again.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting for another change.</param>
    public Task ReloadToolsAsync(CancellationToken cancellationToken = default) => ChangeAsync(
        () =>
        {
            ToolsVersion++;

            return IsRunning ? RestartAsync(cancellationToken) : Task.CompletedTask;
        },
        cancellationToken);

    /// <summary>Replaces the token. Clients configured with the old one are refused from then on.</summary>
    public Task RegenerateTokenAsync(CancellationToken token = default) => ChangeAsync(async () =>
    {
        Token = StudioMcpOptions.NewToken();
        TokenWasReplaced = false;
        await SaveAsync(token);
        await RestartAsync(token);
    }, token);

    /// <summary>Saves the token if it has not been yet, so that one the user copies is the one the next start uses.</summary>
    public Task PersistTokenAsync(CancellationToken token = default) => _tokenSaved || !_loaded ? Task.CompletedTask : ChangeAsync(() => _tokenSaved ? Task.CompletedTask : SaveAsync(token), token);

    private static bool ValidPort(int port) => port is >= 1024 and <= 65535;

    private async Task SaveAsync(CancellationToken token)
    {
        await store.SaveAsync(Configuration with { ProtectedToken = McpSettingsStore.Protect(Token) }, token);
        _tokenSaved = true;
    }

    private async Task RestartAsync(CancellationToken token)
    {
        if (_server is { } old) { _server = null; await old.DisposeAsync(); }
        Error = null;
        if (!Configuration.Enabled || _disposed) return;
        try
        {
            Directory.CreateDirectory(TraceDirectory);
            var options = new StudioMcpOptions
            {
                Port = Configuration.Port, Token = Token, Version = Version, AllowControl = Configuration.AllowControl,
                AllowBuild = Configuration.AllowBuild, AllowLaunch = Configuration.AllowLaunch, AllowSaveDocuments = Configuration.AllowSaveDocuments, TraceDirectory = TraceDirectory,
            };
            // Loading the web server takes most of a second, which the window would stand still for while it starts.
            _server = await Task.Run(() => StudioMcpServer.StartAsync(options, _providers, activity, new ForwardingLoggerProvider(logging), token), token);
            if (_logger.IsEnabled(LogLevel.Information)) _logger.LogInformation("The MCP server is listening on {Endpoint} with {Count} tools", _server.Endpoint, _server.ToolNames.Count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            _logger.LogWarning(ex, "The MCP server could not start");
        }
    }

    private async Task ChangeAsync(Func<Task> change, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(token);
        try { await change(); }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    /// <summary>
    /// Sends the server's log lines to the application's log. The server's own host disposes the providers it was given
    /// when it stops, and the application's logger factory outlives every server, so disposing this does nothing.
    /// </summary>
    private sealed class ForwardingLoggerProvider(ILoggerFactory factory) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => factory.CreateLogger(categoryName);
        public void Dispose() { }
    }

    private static string Version => typeof(McpServerController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(McpServerController).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _gate.WaitAsync();
        try { if (_server is { } server) { _server = null; await server.DisposeAsync(); } }
        finally { _gate.Release(); }
    }
}

using System.Globalization;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// A server that runs.
/// </summary>
internal sealed class RunningServer
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(2);

    private readonly ServerConnection _connection;
    private FileWatch? _watch;

    private RunningServer(ServerDescription description, ServerConnection connection, ServerServices services)
    {
        _connection = connection;
        Description = description;
        Root = services.Workspace.Solution?.Folder;
        Settings = ServerSettings.Read(description.SettingsFiles, Root);
        Messages = new ServerMessages(description, services);
        Problems = new ServerProblems(description.Name, services);
        Abilities = new ServerAbilities(null);
        Texts = new SentTexts(connection, Abilities);
        Edits = new WorkspaceEdits(services.Documents, Texts);
    }

    /// <summary>
    /// What is known about it.
    /// </summary>
    public ServerDescription Description { get; }

    /// <summary>
    /// The folder of the solution. Null when none is open.
    /// </summary>
    public string? Root { get; }

    /// <summary>
    /// Its settings.
    /// </summary>
    public ServerSettings Settings { get; }

    /// <summary>
    /// What it can do.
    /// </summary>
    public ServerAbilities Abilities { get; private set; }

    /// <summary>
    /// The files that it knows.
    /// </summary>
    public SentTexts Texts { get; private set; }

    /// <summary>
    /// What it says to the user.
    /// </summary>
    public ServerMessages Messages { get; }

    /// <summary>
    /// What it has found.
    /// </summary>
    public ServerProblems Problems { get; }

    /// <summary>
    /// Makes the changes that it wants.
    /// </summary>
    public WorkspaceEdits Edits { get; private set; }

    /// <summary>
    /// Ends with the connection.
    /// </summary>
    public Task Ended => _connection.Ended;

    /// <summary>
    /// Begins to talk to a server.
    /// </summary>
    /// <param name="launcher">What started it.</param>
    /// <param name="streams">How to talk to it.</param>
    /// <param name="services">The window.</param>
    public static async Task<RunningServer> StartAsync(IServerLauncher launcher, ServerStreams streams, ServerServices services)
    {
        var description = launcher.Description;
        var connection = new ServerConnection(streams, description.Filter);
        try
        {
            var server = new RunningServer(description, connection, services);
            if (description.Target is { } target)
            {
                connection.Rpc.AddLocalRpcTarget(target, new JsonRpcTargetOptions { AllowNonPublicInvocation = false });
            }

            connection.Rpc.AddLocalRpcTarget(new IncomingCalls(server, services));
            await launcher.AttachAsync(connection.Rpc);
            connection.Rpc.StartListening();
            await server.InitializeAsync(services);

            return server;
        }
        catch
        {
            connection.Dispose();

            throw;
        }
    }

    /// <summary>
    /// The folder of the solution as the protocol wants it.
    /// </summary>
    /// <param name="root">The folder.</param>
    public static JArray FoldersOf(string root) =>
    [
        new JObject
        {
            ["uri"] = FileUri.Of(root),
            ["name"] = Path.GetFileName(root)
        }
    ];

    /// <summary>
    /// Asks the server something. One that can't answer has nothing to say, and its log tells why.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    /// <param name="cancellationToken">Takes the question back.</param>
    /// <returns>The answer. Null when there is none.</returns>
    public async Task<JToken?> AskAsync(string method, object parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connection.AskAsync(method, parameters, cancellationToken);
        }
        catch (Exception error) when (error is RemoteRpcException or ConnectionLostException or ObjectDisposedException)
        {
            Messages.Log($"{method}: {error.Message}");

            return null;
        }
    }

    /// <summary>
    /// Runs one of the server's commands.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task RunAsync(CommandEntry command, CancellationToken cancellationToken = default) => AskAsync("workspace/executeCommand", command, cancellationToken);

    /// <summary>
    /// Ends the server.
    /// </summary>
    public async Task StopAsync()
    {
        _watch?.Dispose();
        Problems.Clear();
        try
        {
            await _connection.AskAsync("shutdown", null).WaitAsync(s_patience);
            await _connection.Rpc.NotifyAsync("exit").WaitAsync(s_patience);
        }
        catch (Exception error) when (error is TimeoutException or RemoteRpcException or ConnectionLostException or ObjectDisposedException)
        {
            // It has gone, or doesn't listen. Without its connection it ends as well.
        }

        _connection.Dispose();
    }

    /// <summary>
    /// The server has ended by itself.
    /// </summary>
    public void Forget()
    {
        _watch?.Dispose();
        Problems.Clear();
        _connection.Dispose();
    }

    private async Task InitializeAsync(ServerServices services)
    {
        var answer = await _connection.AskAsync("initialize", new
        {
            ProcessId = Environment.ProcessId,
            ClientInfo = new
            {
                Name = "WpfStudio"
            },
            Locale = CultureInfo.CurrentUICulture.Name,
            RootPath = Root,
            RootUri = Root is null ? null : FileUri.Of(Root),
            WorkspaceFolders = Root is null ? null : FoldersOf(Root),
            InitializationOptions = Description.Options,
            Capabilities = ClientAbilities.All,
            Trace = "off"
        });
        Abilities = new ServerAbilities(answer.Part("capabilities"));
        Texts = new SentTexts(_connection, Abilities);
        Edits = new WorkspaceEdits(services.Documents, Texts);
        _connection.Tell("initialized", new { });
        if (Description.Sections.Count > 0)
        {
            _connection.Tell("workspace/didChangeConfiguration", new
            {
                Settings = Settings.Pick(Description.Sections)
            });
        }

        if (Description.WatchedFiles.Count > 0 && Root is not null)
        {
            _watch = new FileWatch(Description.WatchedFiles, Root, _connection, services.Ui);
        }
    }
}

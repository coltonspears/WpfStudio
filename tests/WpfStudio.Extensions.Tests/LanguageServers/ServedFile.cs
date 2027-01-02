using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// An open file that a scripted server knows.
/// </summary>
internal sealed class ServedFile : IAsyncDisposable
{
    private ServedFile(RunningHost host, ScriptedServer server, ScriptedLauncher launcher, MemoryDocument document)
    {
        Host = host;
        Server = server;
        Launcher = launcher;
        Document = document;
    }

    /// <summary>
    /// Everything around it.
    /// </summary>
    public RunningHost Host { get; }

    /// <summary>
    /// The server.
    /// </summary>
    public ScriptedServer Server { get; }

    /// <summary>
    /// What starts the server.
    /// </summary>
    public ScriptedLauncher Launcher { get; }

    /// <summary>
    /// The file.
    /// </summary>
    public MemoryDocument Document { get; }

    /// <summary>
    /// The file's address.
    /// </summary>
    public string Uri => new Uri(Document.Path).AbsoluteUri;

    /// <summary>
    /// Opens a file and waits until the server has heard of it.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="server">The server.</param>
    /// <param name="description">What is known about the server.</param>
    public static async Task<ServedFile> OpenAsync(string text, ScriptedServer server, ServerDescription? description = null)
    {
        var host = await RunningHost.StartAsync();
        host.Workspace.Show("a.script");
        var launcher = description is null ? new ScriptedLauncher(server) : new ScriptedLauncher(server) { Description = description };
        var file = new ServedFile(host, server, launcher, new MemoryDocument(host.Workspace.PathOf("App", "a.script"), text));
        // As in the window, what answers the editor is there before any server.
        _ = host.Get<IEnumerable<IRegionHelper>>();
        host.Get<ILanguageServers>().Add(launcher);
        host.Workspace.Open(file.Document);
        await server.HearAsync("textDocument/didOpen");

        return file;
    }

    /// <summary>
    /// A place in the file.
    /// </summary>
    /// <param name="offset">The place.</param>
    public CodePlace At(int offset) => new(Document.Path, offset);

    /// <summary>
    /// Gets one of the services.
    /// </summary>
    /// <typeparam name="T">The service.</typeparam>
    public T Get<T>()
        where T : notnull => Host.Get<IEnumerable<T>>().Single(service => service.GetType().Assembly == typeof(ILanguageServers).Assembly);

    /// <summary>
    /// Waits for something that happens soon.
    /// </summary>
    /// <param name="happened">Whether it has happened.</param>
    public static async Task WaitAsync(Func<bool> happened)
    {
        for (var turn = 0; turn < 500 && !happened(); turn++)
        {
            await Task.Delay(10);
        }

        Assert.True(happened());
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Host.Get<ILanguageServers>().StopAsync();
        await Host.DisposeAsync();
    }
}

using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Starts and ends one server, and keeps it up to date while it runs.
/// </summary>
internal sealed class ServerSession : IServerControl, IDisposable
{
    // Short enough that problems follow the typing, and long enough that a word isn't sent letter by letter.
    private static readonly TimeSpan s_typingPause = TimeSpan.FromMilliseconds(150);

    private readonly IServerLauncher _launcher;
    private readonly ServerServices _services;
    private readonly IMessenger _messenger;
    private readonly Pause _pause;
    private bool _isLoaded;
    private bool _isStarting;
    private bool _isWanted;

    /// <summary>
    /// Makes the session. Nothing starts before the first file for the server is open.
    /// </summary>
    /// <param name="launcher">What starts the server.</param>
    /// <param name="services">The window.</param>
    /// <param name="messenger">Tells when the server has heard of a change.</param>
    public ServerSession(IServerLauncher launcher, ServerServices services, IMessenger messenger)
    {
        _launcher = launcher;
        _services = services;
        _messenger = messenger;
        _pause = new Pause(services.Ui, s_typingPause, SyncAll);
    }

    /// <summary>
    /// The server. Null while it doesn't run.
    /// </summary>
    public RunningServer? Server { get; private set; }

    /// <inheritdoc/>
    public Task StartAsync() => _services.Ui.RunAsync(BeginAsync);

    /// <inheritdoc/>
    public Task StopAsync() => _services.Ui.RunAsync(EndAsync);

    /// <inheritdoc/>
    public void Dispose() => _pause.Dispose();

    /// <summary>
    /// A file was opened.
    /// </summary>
    /// <param name="document">The file.</param>
    public void Open(IIdeDocument document)
    {
        if (_launcher.LanguageOf(document) is not { } language)
        {
            return;
        }

        if (!_isLoaded)
        {
            _isLoaded = true;
            _ = LoadAsync();
        }
        else if (Server is { } server)
        {
            Tell(server, server.Texts.Open(document, language));
        }
    }

    /// <summary>
    /// The text of a file changed.
    /// </summary>
    /// <param name="document">The file.</param>
    public void Edit(IIdeDocument document)
    {
        if (Server?.Texts.Find(document.Path) is not null)
        {
            _pause.Restart();
        }
    }

    /// <summary>
    /// A file was saved.
    /// </summary>
    /// <param name="document">The file.</param>
    public void Save(IIdeDocument document)
    {
        if (Server?.Texts.Find(document.Path) is { } text)
        {
            Server.Texts.Save(text);
        }
    }

    /// <summary>
    /// A file was closed.
    /// </summary>
    /// <param name="document">The file.</param>
    public void Close(IIdeDocument document)
    {
        if (Server?.Texts.Find(document.Path) is { } text)
        {
            Server.Texts.Close(text);
        }
    }

    /// <summary>
    /// Finds a file that the server knows, and tells it what has changed since in any file, because its answers can come from all of them.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The file with the server. Null when the server doesn't know it.</returns>
    public KnownText? Find(string path)
    {
        SyncAll();

        return Server is { } server && server.Texts.Find(path) is { } text ? new KnownText(server, text) : null;
    }

    /// <summary>
    /// Starts the server again when it runs for another solution than the open one.
    /// </summary>
    /// <param name="root">The folder of the open solution.</param>
    public async Task MoveAsync(string? root)
    {
        if (Server is not { } server || string.Equals(server.Root, root, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await EndAsync();
        if (_services.Documents.Open.Any(document => _launcher.LanguageOf(document) is not null))
        {
            await BeginAsync();
        }
        else
        {
            _isLoaded = false;
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            await _launcher.LoadAsync(this);
        }
        catch (Exception error)
        {
            ShowFailure(error.Message);
        }
    }

    private async Task<bool> BeginAsync()
    {
        _isWanted = true;
        if (_isStarting || Server is not null)
        {
            return true;
        }

        _isStarting = true;
        try
        {
            // Extensions start a process here and wait for it, which must not stop the window.
            if (await Task.Run(() => _launcher.ActivateAsync()) is not { } streams)
            {
                return false;
            }

            await UseAsync(await RunningServer.StartAsync(_launcher, streams, _services));

            return Server is not null;
        }
        catch (Exception error)
        {
            ShowFailure(await _launcher.OnFailedAsync(error) ?? error.Message);

            return false;
        }
        finally
        {
            _isStarting = false;
        }
    }

    private async Task UseAsync(RunningServer server)
    {
        // Its owner may have changed its mind while it started.
        if (!_isWanted)
        {
            await server.StopAsync();

            return;
        }

        Server = server;
        foreach (var document in _services.Documents.Open)
        {
            if (_launcher.LanguageOf(document) is { } language)
            {
                Tell(server, server.Texts.Open(document, language));
            }
        }

        _ = WatchAsync(server);
        await _launcher.OnReadyAsync();
    }

    private async Task<bool> EndAsync()
    {
        _isWanted = false;
        if (Server is not { } server)
        {
            return false;
        }

        Server = null;
        await server.StopAsync();

        return true;
    }

    private async Task WatchAsync(RunningServer server)
    {
        await server.Ended;
        if (!ReferenceEquals(Server, server))
        {
            return;
        }

        Server = null;
        server.Forget();
        ShowFailure("the language server has stopped.");
    }

    private void SyncAll()
    {
        if (Server is not { } server)
        {
            return;
        }

        foreach (var text in server.Texts.All.ToList())
        {
            Sync(server, text);
        }
    }

    private void Sync(RunningServer server, SentText text)
    {
        var now = server.Texts.Sync(text);
        if (!ReferenceEquals(now, text))
        {
            Tell(server, now);
        }
    }

    private void Tell(RunningServer server, SentText text) => _messenger.Send(new TextSentMessage(new KnownText(server, text)));

    private void ShowFailure(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        var description = _launcher.Description;
        _services.InfoBars.Show(new InfoBarContribution($"{description.Name}: {text}", InfoBarKind.Warning, description.Owner)
        {
            Actions = [new InfoBarAction("Start again", StartAsync)]
        });
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// The servers of all extensions.
/// </summary>
internal sealed class LanguageServers : ObservableRecipient, ILanguageServers, IServerDirectory, IRecipient<DocumentChangedMessage>, IRecipient<SolutionChangedMessage>
{
    private readonly List<ServerSession> _sessions = [];
    private readonly ServerServices _services;

    /// <summary>
    /// Begins to follow the open files.
    /// </summary>
    /// <param name="services">The window.</param>
    /// <param name="messenger">Tells what happens to files and solutions.</param>
    public LanguageServers(ServerServices services, IMessenger messenger)
        : base(messenger)
    {
        _services = services;
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Add(IServerLauncher launcher)
    {
        var session = new ServerSession(launcher, _services, Messenger);
        _sessions.Add(session);
        foreach (var document in _services.Documents.Open)
        {
            session.Open(document);
        }
    }

    /// <inheritdoc/>
    public async Task StopAsync()
    {
        IsActive = false;
        await Task.WhenAll(_sessions.Select(session => session.StopAsync()));
        foreach (var session in _sessions)
        {
            session.Dispose();
        }

        _sessions.Clear();
    }

    /// <inheritdoc/>
    public IReadOnlyList<KnownText> Find(string path, string ability) =>
    [
        .. _sessions
            .Where(session => session.Server?.Abilities.Has(ability) == true)
            .Select(session => session.Find(path))
            .OfType<KnownText>()
    ];

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        foreach (var session in _sessions)
        {
            Tell(session, message);
        }
    }

    /// <inheritdoc/>
    public void Receive(SolutionChangedMessage message)
    {
        foreach (var session in _sessions)
        {
            _ = session.MoveAsync(message.After?.Folder);
        }
    }

    private static void Tell(ServerSession session, DocumentChangedMessage message)
    {
        switch (message.Change)
        {
            case DocumentChange.Opened:
                session.Open(message.Document);
                break;
            case DocumentChange.Edited:
                session.Edit(message.Document);
                break;
            case DocumentChange.Saved:
                session.Save(message.Document);
                break;
            case DocumentChange.Closed:
                session.Close(message.Document);
                break;
        }
    }
}

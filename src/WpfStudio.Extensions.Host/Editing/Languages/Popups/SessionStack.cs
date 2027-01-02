using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Language.Intellisense;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// What extensions have open over one editor. The last gets the keys first.
/// </summary>
internal sealed class SessionStack : IIntellisenseSessionStack
{
    private readonly ObservableCollection<IIntellisenseSession> _sessions = [];

    /// <summary>
    /// Begins with nothing open.
    /// </summary>
    public SessionStack() => Sessions = new ReadOnlyObservableCollection<IIntellisenseSession>(_sessions);

    /// <inheritdoc/>
    public ReadOnlyObservableCollection<IIntellisenseSession> Sessions { get; }

    /// <inheritdoc/>
    public IIntellisenseSession? TopSession => _sessions.FirstOrDefault();

    /// <inheritdoc/>
    public void PushSession(IIntellisenseSession session) => _sessions.Insert(0, session);

    /// <inheritdoc/>
    public IIntellisenseSession? PopSession()
    {
        var top = TopSession;
        if (top is not null)
        {
            _sessions.RemoveAt(0);
        }

        return top;
    }

    /// <inheritdoc/>
    public void MoveSessionToTop(IIntellisenseSession session)
    {
        var index = _sessions.IndexOf(session);
        if (index > 0)
        {
            _sessions.Move(index, 0);
        }
    }

    /// <inheritdoc/>
    public void CollapseAllSessions()
    {
        foreach (var session in _sessions.ToList())
        {
            session.Collapse();
        }
    }

    /// <summary>
    /// Takes a session off, wherever it stands.
    /// </summary>
    /// <param name="session">The session.</param>
    public void Remove(IIntellisenseSession session) => _sessions.Remove(session);
}

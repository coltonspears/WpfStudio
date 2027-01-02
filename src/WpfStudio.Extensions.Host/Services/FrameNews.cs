using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Packages;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Passes on what happens to the tabs of files and to extensions' windows.
/// </summary>
internal sealed class FrameNews : ObservableRecipient, IFrameNews, IRecipient<RunningDocumentChangedMessage>, IRecipient<FrameCreatedMessage>, IRecipient<PaneShownMessage>
{
    private readonly WindowFrames _windows;
    private IVsWindowFrame? _active;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="windows">The frames of extensions' windows.</param>
    /// <param name="running">The open files.</param>
    /// <param name="messenger">Tells of both.</param>
    public FrameNews(WindowFrames windows, IRunningDocuments running, IMessenger messenger)
        : base(messenger)
    {
        _windows = windows;
        _active = running.Active?.Frame;
        IsActive = true;
    }

    /// <inheritdoc/>
    public Registrations<IVsWindowFrameEvents> Listeners { get; } = new();

    /// <inheritdoc/>
    public void Receive(RunningDocumentChangedMessage message)
    {
        var frame = message.Document.Frame;
        switch (message.Change)
        {
            case DocumentChange.Opened:
                Tell(listener => listener.OnFrameCreated(frame));
                Tell(listener => listener.OnFrameIsVisibleChanged(frame, newIsVisible: true));
                break;
            case DocumentChange.Activated:
                Activate(frame);
                break;
            case DocumentChange.Closed:
                if (ReferenceEquals(_active, frame))
                {
                    Activate(null);
                }

                Tell(listener => listener.OnFrameIsVisibleChanged(frame, newIsVisible: false));
                Tell(listener => listener.OnFrameDestroyed(frame));
                break;
        }
    }

    /// <inheritdoc/>
    public void Receive(FrameCreatedMessage message) => Tell(listener => listener.OnFrameCreated(message.Frame));

    /// <inheritdoc/>
    public void Receive(PaneShownMessage message)
    {
        if (_windows.Find(message.Id) is not { } frame)
        {
            return;
        }

        frame.OnShown(message.IsShown);
        Tell(listener => listener.OnFrameIsVisibleChanged(frame, message.IsShown));
        Tell(listener => listener.OnFrameIsOnScreenChanged(frame, message.IsShown));
    }

    private void Activate(IVsWindowFrame? frame)
    {
        var last = _active;
        if (ReferenceEquals(last, frame))
        {
            return;
        }

        _active = frame;
        if (last is not null)
        {
            Tell(listener => listener.OnFrameIsOnScreenChanged(last, newIsOnScreen: false));
        }

        if (frame is not null)
        {
            Tell(listener => listener.OnFrameIsOnScreenChanged(frame, newIsOnScreen: true));
        }

        Tell(listener => listener.OnActiveFrameChanged(last, frame));
    }

    private void Tell(Action<IVsWindowFrameEvents> news)
    {
        foreach (var listener in Listeners.Items)
        {
            news(listener);
        }
    }
}

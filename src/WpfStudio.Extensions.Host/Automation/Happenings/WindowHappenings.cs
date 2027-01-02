using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of the tabs of documents.
/// </summary>
internal sealed class WindowHappenings : ObservableRecipient, WindowEvents, IRecipient<RunningDocumentChangedMessage>
{
    private readonly IAutomation _automation;
    private Window? _last;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of documents.</param>
    public WindowHappenings(IAutomation automation, IMessenger messenger)
        : base(messenger)
    {
        _automation = automation;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispWindowEvents_WindowClosingEventHandler? WindowClosing;

    /// <inheritdoc/>
    public event _dispWindowEvents_WindowActivatedEventHandler? WindowActivated;

    /// <inheritdoc/>
    public event _dispWindowEvents_WindowCreatedEventHandler? WindowCreated;

    /// <inheritdoc/>
    public event _dispWindowEvents_WindowMovedEventHandler? WindowMoved
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public void Receive(RunningDocumentChangedMessage message)
    {
        var window = _automation.Of(message.Document).ActiveWindow;
        switch (message.Change)
        {
            case DocumentChange.Opened:
                WindowCreated?.Invoke(window);
                break;
            case DocumentChange.Activated:
                WindowActivated?.Invoke(window, _last);
                _last = window;
                break;
            case DocumentChange.Closed:
                WindowClosing?.Invoke(window);
                _last = ReferenceEquals(_last, window) ? null : _last;
                break;
        }
    }
}

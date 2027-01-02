using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// A pane of an extension. It is there as soon as a window layout names it, and gets its content once the extension is there
/// and the pane is shown.
/// </summary>
public sealed partial class ExtensionPaneViewModel : ObservableObject
{
    private readonly IMessenger _messenger;
    private ContributedPane? _pane;

    /// <summary>
    /// Creates a pane that waits for its extension.
    /// </summary>
    public ExtensionPaneViewModel(string id, string title, IMessenger messenger)
    {
        _messenger = messenger;
        Id = id;
        Title = title;
    }

    /// <summary>
    /// The pane's id in the layout.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Where it opens the first time.
    /// </summary>
    public PaneSide Side => _pane?.Side ?? PaneSide.Bottom;

    /// <summary>
    /// Its title.
    /// </summary>
    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>
    /// The buttons that the extension has for the pane. Null when it has none.
    /// </summary>
    [ObservableProperty]
    public partial ContributedToolbarViewModel? Toolbar { get; set; }

    /// <summary>
    /// What the extension shows in it, or null before it was shown for the first time.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContent))]
    public partial object? Content { get; private set; }

    /// <summary>
    /// Whether the extension has filled the pane.
    /// </summary>
    public bool HasContent => Content is not null;

    /// <summary>
    /// What to say while there is no content.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "This pane belongs to an extension that isn't installed or is turned off.";

    /// <summary>
    /// Whether the pane can be seen now, which it can't behind another tab.
    /// </summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    [RelayCommand]
    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        if (_pane is not { } pane || Content is not null)
        {
            return;
        }

        Status = $"Starting {pane.Owner}…";
        try
        {
            Content = await pane.Handler.CreateAsync(pane, cancellationToken);
            if (IsShown)
            {
                _messenger.Send(new PaneShownMessage(Id, IsShown: true));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = $"{pane.Owner} could not open this pane: {error.Message}";
            _messenger.Send(new ExtensionTroubleMessage(pane.Owner, error));
        }
    }

    /// <summary>
    /// Tells the pane that its extension is there.
    /// </summary>
    public void Connect(ContributedPane pane)
    {
        _pane = pane;
        Status = $"{pane.Owner} has not opened this pane yet.";
        if (IsShown)
        {
            OpenOnce();
        }
    }

    /// <summary>
    /// Makes the content now, for an extension that wants to fill the pane before it shows.
    /// </summary>
    public Task FillAsync() => OpenCommand.ExecutionTask is { IsCompleted: false } running ? running : OpenCommand.ExecuteAsync(null);

    partial void OnIsShownChanged(bool value)
    {
        if (HasContent)
        {
            _messenger.Send(new PaneShownMessage(Id, value));
        }

        if (value)
        {
            OpenOnce();
        }
    }

    // A command that is run again stops its first run, and the extension would have to begin anew.
    private void OpenOnce()
    {
        if (OpenCommand.CanExecute(null))
        {
            OpenCommand.Execute(null);
        }
    }
}

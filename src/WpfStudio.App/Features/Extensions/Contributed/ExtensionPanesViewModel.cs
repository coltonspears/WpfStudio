using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Services;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// The panes of extensions, including those that a saved layout names before their extension is there.
/// </summary>
public sealed class ExtensionPanesViewModel : ObservableRecipient, IRecipient<ContributionsChangedMessage>
{
    private readonly IContributionRegistry _registry;
    private readonly ContributedCommandsViewModel _commands;
    private readonly Dictionary<string, ExtensionPaneViewModel> _panes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _connected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates the view model.
    /// </summary>
    public ExtensionPanesViewModel(IContributionRegistry registry, ContributedCommandsViewModel commands, IMessenger messenger)
        : base(messenger)
    {
        _registry = registry;
        _commands = commands;
        IsActive = true;
    }

    /// <summary>
    /// The pane with an id. A new one waits for its extension.
    /// </summary>
    public ExtensionPaneViewModel For(string id, string title)
    {
        if (!_panes.TryGetValue(id, out var pane))
        {
            pane = new ExtensionPaneViewModel(id, title, Messenger);
            _panes[id] = pane;
            Connect(pane);
        }

        return pane;
    }

    /// <summary>
    /// Shows a pane.
    /// </summary>
    public void Show(string id)
    {
        For(id, _registry.FindPane(id)?.Title ?? id);
        Messenger.Send(new ShowToolMessage(id));
    }

    /// <summary>
    /// Puts a pane away.
    /// </summary>
    public void Close(string id) => Messenger.Send(new ClosePaneMessage(id));

    /// <summary>
    /// Gives a pane a row of buttons.
    /// </summary>
    public void SetToolbar(string id, string place)
    {
        var toolbar = _commands.ToolbarAt(place);
        toolbar.RefreshCommand.Execute(null);
        For(id, id).Toolbar = toolbar;
    }

    /// <inheritdoc/>
    public void Receive(ContributionsChangedMessage message)
    {
        foreach (var pane in _panes.Values)
        {
            Connect(pane);
        }
    }

    private void Connect(ExtensionPaneViewModel pane)
    {
        if (_registry.FindPane(pane.Id) is { } contributed && _connected.Add(pane.Id))
        {
            pane.Connect(contributed);
        }
    }
}

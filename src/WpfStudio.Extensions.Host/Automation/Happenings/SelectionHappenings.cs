using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the event of another selection in the Solution Explorer.
/// </summary>
internal sealed class SelectionHappenings : ObservableRecipient, SelectionEvents, IRecipient<IdeStateChangedMessage>
{
    private string? _last;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="messenger">Tells of the selection.</param>
    public SelectionHappenings(IMessenger messenger)
        : base(messenger)
    {
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispSelectionEvents_OnChangeEventHandler? OnChange;

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message)
    {
        if (_last == message.State.SelectedPath)
        {
            return;
        }

        _last = message.State.SelectedPath;
        OnChange?.Invoke();
    }
}

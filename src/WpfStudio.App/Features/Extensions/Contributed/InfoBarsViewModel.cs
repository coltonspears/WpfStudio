using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// The messages across the top of the window.
/// </summary>
public sealed partial class InfoBarsViewModel : ObservableObject, IIdeInfoBars
{
    private readonly IMessenger _messenger;

    /// <summary>
    /// Creates the view model without any message.
    /// </summary>
    public InfoBarsViewModel(IMessenger messenger)
    {
        _messenger = messenger;
    }

    /// <summary>
    /// The messages, the oldest first.
    /// </summary>
    public ObservableCollection<InfoBarViewModel> Items { get; } = [];

    [RelayCommand]
    private void Close(InfoBarViewModel? item)
    {
        if (item is not null && Items.Remove(item))
        {
            Guard(item, item.NotifyClosed);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunAsync(InfoBarAction? action)
    {
        if (action is null || Items.FirstOrDefault(item => item.Actions.Contains(action)) is not { } owner)
        {
            return;
        }

        try
        {
            await action.RunAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _messenger.Send(new ExtensionTroubleMessage(owner.Owner, error));
        }
    }

    /// <inheritdoc/>
    public IDisposable Show(InfoBarContribution infoBar)
    {
        var item = new InfoBarViewModel(infoBar);
        Items.Add(item);
        return new Shown(this, item);
    }

    private void Guard(InfoBarViewModel item, Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _messenger.Send(new ExtensionTroubleMessage(item.Owner, error));
        }
    }

    private sealed class Shown : IDisposable
    {
        private readonly InfoBarsViewModel _infoBars;
        private readonly InfoBarViewModel _item;

        public Shown(InfoBarsViewModel infoBars, InfoBarViewModel item)
        {
            _infoBars = infoBars;
            _item = item;
        }

        public void Dispose() => _infoBars.Items.Remove(_item);
    }
}

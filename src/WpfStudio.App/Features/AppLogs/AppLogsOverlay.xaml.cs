using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfStudio.App.Features.AppLogs;

/// <summary>The log entries, filters and the selected entry. DataContext: <see cref="AppLogsViewModel"/>.</summary>
public partial class AppLogsOverlay : UserControl
{
    private AppLogsViewModel? _model;

    public AppLogsOverlay()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            if (_model is not null) _model.EndRequested -= ShowEnd;
            _model = args.NewValue as AppLogsViewModel;
            if (_model is not null) _model.EndRequested += ShowEnd;
        };
    }

    /// <summary>Following: the newest entry in view, once the list has its new rows.</summary>
    private void ShowEnd(object? sender, EventArgs args) => _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        int count = EntryList.Items.Count;
        if (_model is { Follow: true } && count > 0) EntryList.ScrollIntoView(EntryList.Items[count - 1]);
    });

    /// <summary>
    /// Scrolling up by hand turns Follow off, and scrolling back to the end turns it on. Only scrolling the user does counts: the pointer
    /// or the keyboard is on the list, and the list did not grow or shrink in the same change.
    /// </summary>
    private void EntriesScrolled(object sender, ScrollChangedEventArgs args)
    {
        if (_model is null || args.ExtentHeightChange != 0 || args.ViewportHeightChange != 0 || !(EntryList.IsMouseOver || EntryList.IsKeyboardFocusWithin)) return;
        if (args.VerticalChange < 0 && _model.Follow) _model.Follow = false;
        else if (args.VerticalChange > 0 && args.VerticalOffset + args.ViewportHeight >= args.ExtentHeight - 0.5 && !_model.Follow) _model.Follow = true;
    }
}

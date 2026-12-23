using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Views;

/// <summary>Settings: the page list with its search, and the page that was chosen.</summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        Search = new(ReadSettings);
        Search.Chosen += Show;
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(SearchBox), DispatcherPriority.Input);
            else Search.Query = "";
        };
    }

    public SettingsSearch Search { get; }

    private IReadOnlyList<SettingsSearchResult> ReadSettings() =>
        SettingsSearch.Read(this, PageList.Items.OfType<ListBoxItem>().Where(item => item.Tag is string).ToDictionary(item => (string)item.Tag, item => (string)item.Content));

    /// <summary>Opens the page of a setting that was found, scrolls to it and marks it for a moment.</summary>
    private void Show(SettingsSearchResult result)
    {
        if (DataContext is not ShellViewModel shell) return;
        shell.SettingsPage = result.Page;
        if (result.Element is not { } element) return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            var row = element.Parent as FrameworkElement ?? element;
            // A little more than the row, so it does not end up right at the edge.
            row.BringIntoView(new Rect(0, -60, row.ActualWidth, row.ActualHeight + 120));
            if (element is not TextBlock name || TryFindResource("AccentSoftBrush") is not SolidColorBrush accent) return;
            var mark = new SolidColorBrush(accent.Color);
            name.Background = mark;
            var fade = new ColorAnimation(Colors.Transparent, TimeSpan.FromSeconds(1.2)) { BeginTime = TimeSpan.FromSeconds(0.8) };
            fade.Completed += (_, _) => name.ClearValue(TextBlock.BackgroundProperty);
            mark.BeginAnimation(SolidColorBrush.ColorProperty, fade);
        }, DispatcherPriority.Loaded);
    }
}

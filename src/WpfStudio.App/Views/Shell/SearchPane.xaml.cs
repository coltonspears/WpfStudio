using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfStudio.App.Views.Shell;

public partial class SearchPane : UserControl
{
    public SearchPane() => InitializeComponent();

    private void ShowEarlierMenu(object sender, RoutedEventArgs args)
    {
        if (EarlierButton.ContextMenu is not { } menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = EarlierButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}

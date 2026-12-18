using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Features.WindowLayouts;

public partial class WindowLayoutSettingsView : UserControl
{
    public WindowLayoutSettingsView() => InitializeComponent();

    /// <summary>The rules and the list are read when this page is first shown, not when the window starts.</summary>
    private void ReadLayouts(object sender, RoutedEventArgs args) => (DataContext as WindowLayoutsViewModel)?.EnsureLoaded();
}

using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Views.Shell;

public partial class OutputPane : UserControl
{
    public OutputPane() => InitializeComponent();

    private void Find(object sender, RoutedEventArgs e) => Log.Find();
}

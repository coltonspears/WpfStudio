using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.AppKeys;

public partial class AppKeysOverlay : UserControl
{
    public AppKeysOverlay() => InitializeComponent();

    // Double-click or Enter on a key or a problem goes to its line; so does the link in its row.
    private void OnTableDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Table, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: AppKeysTableRow row }) return;
        e.Handled = true;
        Run(Model?.GoToCommand, row);
    }

    private void OnTableKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Table.SelectedItem is not AppKeysTableRow row) return;
        e.Handled = true;
        Run(Model?.GoToCommand, row);
    }

    private void OnProblemsDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Problems, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: AppKeysFindingRow row }) return;
        e.Handled = true;
        Run(Model?.GoToFindingCommand, row);
    }

    private void OnProblemsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Problems.SelectedItem is not AppKeysFindingRow row) return;
        e.Handled = true;
        Run(Model?.GoToFindingCommand, row);
    }

    private AppKeysViewModel? Model => DataContext as AppKeysViewModel;

    private static void Run(ICommand? command, object row)
    {
        if (command is not null && command.CanExecute(row)) command.Execute(row);
    }
}

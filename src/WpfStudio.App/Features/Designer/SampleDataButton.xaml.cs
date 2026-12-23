using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.Designer;

/// <summary>The toolbar button that opens the sample data panel of a preview.</summary>
public partial class SampleDataButton : UserControl
{
    public SampleDataButton() => InitializeComponent();

    /// <summary>For the actions that lead elsewhere: the panel would stay in front of what they open.</summary>
    private void CloseAfter(object sender, RoutedEventArgs args) => Opener.IsChecked = false;

    private void CommitMember(object sender, KeyboardFocusChangedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is SampleMemberViewModel member) member.CommitCommand.Execute(null);
    }
}

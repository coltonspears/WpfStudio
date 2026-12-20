using System.Windows.Controls;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Views.Shell;

public partial class TestsPane : UserControl
{
    public TestsPane()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => TellShown();
        DataContextChanged += (_, _) => TellShown();
    }

    // Looking for tests makes the language worker compile test projects, so it waits until somebody looks at the list.
    private void TellShown()
    {
        if (DataContext is ShellViewModel shell) shell.Tests.IsShown = IsVisible;
    }
}

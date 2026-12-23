using System.Windows.Controls;

namespace WpfStudio.App.Views.Shell;

public partial class SolutionExplorerPane : UserControl
{
    public SolutionExplorerPane() => InitializeComponent();

    /// <summary>Typing filters the list of projects as soon as it opens.</summary>
    private void FocusProjectFilter(object? sender, EventArgs e) => ProjectFilter.Focus();
}

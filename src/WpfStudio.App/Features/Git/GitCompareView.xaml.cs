using System.Windows.Controls;

namespace WpfStudio.App.Features.Git;

/// <summary>The Compare tab: a branch, tag or commit chosen from a list against the working tree.</summary>
public partial class GitCompareView : UserControl
{
    public GitCompareView() => InitializeComponent();
}

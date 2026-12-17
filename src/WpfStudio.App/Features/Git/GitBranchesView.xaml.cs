using System.Windows.Controls;

namespace WpfStudio.App.Features.Git;

/// <summary>The Branches tab: every branch and tag, filtered, with switch, track, merge, rename, delete, upstream and new-branch actions.</summary>
public partial class GitBranchesView : UserControl
{
    public GitBranchesView() => InitializeComponent();
}

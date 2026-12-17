using System.Windows.Controls;

namespace WpfStudio.App.Features.Git;

/// <summary>The History tab's inline form for a new branch or tag at a commit, checking the name as it is typed.</summary>
public partial class GitRefForm : UserControl
{
    public GitRefForm() => InitializeComponent();
}

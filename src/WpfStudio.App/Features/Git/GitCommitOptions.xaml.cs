using System.Windows.Controls;

namespace WpfStudio.App.Features.Git;

/// <summary>Commit options under the commit button: amend, recent messages, commit and push, undo last commit and fix up.</summary>
public partial class GitCommitOptions : UserControl
{
    public GitCommitOptions() => InitializeComponent();
}

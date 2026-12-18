using System.Windows.Controls;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>The results of comparing views with their snapshots, and the selected one's pictures. DataContext: <see cref="ViewSnapshotsViewModel"/>.</summary>
public partial class ViewSnapshotsOverlay : UserControl
{
    public ViewSnapshotsOverlay() => InitializeComponent();
}

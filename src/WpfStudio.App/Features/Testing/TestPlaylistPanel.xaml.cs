namespace WpfStudio.App.Features.Testing;

/// <summary>
/// What the Tests pane shows over its list for playlists and repeated runs. DataContext is <see cref="TestsViewModel"/>; the pane builds it
/// the first time one of them is shown.
/// </summary>
public partial class TestPlaylistPanel
{
    public TestPlaylistPanel() => InitializeComponent();
}

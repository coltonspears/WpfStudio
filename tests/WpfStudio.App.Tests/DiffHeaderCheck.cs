using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfStudio.App.Controls.Diff;

namespace WpfStudio.App.Tests;

/// <summary>
/// The header of a diff in a tab that is built before it is opened, as a commit's is in the Git pane. It was never bound, so it named no
/// file and its button did nothing. Part of the window test because the diff view needs the application's resources.
/// </summary>
internal static class DiffHeaderCheck
{
    /// <param name="idle">Waits until what changed is laid out and bound.</param>
    public static async Task IsBoundInATabThatOpensLaterAsync(Func<Task> idle)
    {
        var name = new TextBlock();
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChangedFile.Name)));
        name.SetBinding(FrameworkElement.DataContextProperty, new Binding(nameof(Commit.Selected)));
        name.SetBinding(FrameworkElement.ToolTipProperty, new Binding("DataContext." + nameof(Commit.Title))
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DiffView), 1)
        });
        var commits = new TabItem
        {
            Content = new DiffView
            {
                Header = name
            }
        };
        var window = new Window
        {
            Content = new TabControl
            {
                Items = { new TabItem(), commits }
            },
            DataContext = new Commit(new ChangedFile("First.cs"), "First"),
            Width = 800,
            Height = 300,
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0
        };
        window.Show();
        try
        {
            await idle();
            commits.IsSelected = true;
            await idle();
            Assert.True(name.IsVisible);
            Assert.Equal("First.cs", name.Text);
            Assert.Equal("First", name.ToolTip);

            window.DataContext = new Commit(new ChangedFile("Second.cs"), "Second");
            await idle();
            Assert.Equal("Second.cs", name.Text);
            Assert.Equal("Second", name.ToolTip);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed record ChangedFile(string Name);

    private sealed record Commit(ChangedFile Selected, string Title);
}

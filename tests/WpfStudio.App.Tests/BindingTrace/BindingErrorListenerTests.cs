using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Tests.BindingTrace;

public sealed class BindingErrorListenerTests
{
    /// <summary>
    /// The window test relies on this: for a long time its listener was given nothing, and no broken binding could fail it.
    /// </summary>
    [Fact]
    public Task ABindingToANameThatIsNotThereIsCollectedOnce() => WpfTest.RunAsync(() =>
    {
        using var errors = BindingErrorListener.Start();
        BindText("Renamed");
        BindText("Renamed");
        Assert.Contains("'Renamed' property not found", Assert.Single(errors.Messages));
    });

    [Fact]
    public Task NothingIsCollectedAfterItIsDisposed() => WpfTest.RunAsync(() =>
    {
        var errors = BindingErrorListener.Start();
        errors.Dispose();
        BindText("Renamed");
        Assert.Empty(errors.Messages);
    });

    /// <summary>
    /// A check with a listener of its own can run in the middle of the window test without making that one deaf.
    /// </summary>
    [Fact]
    public Task AListenerGoesOnAfterOneThatStartedLaterHasEnded() => WpfTest.RunAsync(() =>
    {
        using var outer = BindingErrorListener.Start();
        using (var inner = BindingErrorListener.Start())
        {
            BindText("During");
            Assert.Contains("'During' property not found", Assert.Single(inner.Messages));
        }
        BindText("After");
        Assert.Equal(2, outer.Messages.Count);
        Assert.Contains("'After' property not found", outer.Messages[1]);
    });

    /// <summary>
    /// Only what WPF's own row template reports about a row that is gone is left out; a column's binding is not.
    /// </summary>
    [Theory]
    [InlineData(nameof(Row.Name), 0)]
    [InlineData("Renamed", 1)]
    public Task ARowThatIsThrownAwayBeforeItIsBoundIsNoError(string path, int expected) => WpfTest.RunAsync(() =>
    {
        using var errors = BindingErrorListener.Start();
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            ItemsSource = new[] { new Row("A") }
        };
        grid.Columns.Add(new DataGridTextColumn
        {
            Binding = new Binding(path)
        });
        var window = new Window
        {
            Content = grid,
            Width = 300,
            Height = 200,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false
        };
        window.Show();
        try
        {
            WpfTest.Settle();
            grid.ItemsSource = new[] { new Row("B") };
            // Makes B's row without ending the layout, which is when WPF would attach its bindings.
            grid.Measure(new Size(300, 200));
            grid.ItemsSource = new[] { new Row("C") };
            WpfTest.Settle();
            Assert.Equal(expected, errors.Messages.Count);
        }
        finally
        {
            window.Close();
        }
    });

    private static void BindText(string path)
    {
        var text = new TextBlock
        {
            DataContext = new Row("A")
        };
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        WpfTest.Settle();
    }

    private sealed record Row(string Name);
}

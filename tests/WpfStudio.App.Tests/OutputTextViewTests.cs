using System.Windows;
using WpfStudio.App.Features.Output;
using WpfStudio.App.Tests.BindingTrace;

namespace WpfStudio.App.Tests;

public sealed class OutputTextViewTests
{
    [Fact]
    public Task FollowsTheEndUntilTheReaderScrollsUp() => WpfTest.RunAsync(() =>
    {
        // The scroll bar is bound to the view's place in the text, and refuses one that is not a number it can show.
        using var errors = BindingErrorListener.Start();
        var log = new OutputLog("Build");
        var view = new OutputTextView { Log = log };
        var window = new Window { Content = view, Width = 500, Height = 200, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            for (var index = 0; index < 200; index++) log.Append($"line {index}");
            WpfTest.Settle();
            Assert.Equal(log.Text, view.Text);
            Assert.True(AtEnd(view), $"{view.VerticalOffset} + {view.ViewportHeight} of {view.ExtentHeight}");

            view.ScrollToHome();
            WpfTest.Settle();
            log.Append("later");
            WpfTest.Settle();
            Assert.Equal(0, view.VerticalOffset);
            Assert.EndsWith("later" + Environment.NewLine, view.Text, StringComparison.Ordinal);

            log.Clear();
            Assert.Empty(view.Text);
            Assert.Empty(errors.Messages);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task ShowsTheLogItIsGiven() => WpfTest.RunAsync(() =>
    {
        var build = new OutputLog("Build");
        var tests = new OutputLog("Tests");
        build.Append("built");
        tests.Append("1 passed");
        var view = new OutputTextView { Log = build };
        view.Log = tests;
        build.Append("built again");
        Assert.Equal("1 passed" + Environment.NewLine, view.Text);
    });

    private static bool AtEnd(OutputTextView view) => view.VerticalOffset + view.ViewportHeight >= view.ExtentHeight - 1;
}

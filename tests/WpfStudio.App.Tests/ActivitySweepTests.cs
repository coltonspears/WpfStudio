using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

/// <summary>The highlight of a thin progress bar moves while it is in view, and at no other time.</summary>
public sealed class ActivitySweepTests
{
    [Fact]
    public Task AHiddenBarStandsStill() => WpfTest.RunAsync(() =>
    {
        var sweep = new ActivitySweep
        {
            Height = 2
        };
        var bar = new Border
        {
            Child = sweep,
            Visibility = Visibility.Collapsed
        };
        var window = new Window
        {
            Content = bar,
            Width = 300,
            Height = 200,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };
        window.Show();
        try
        {
            WpfTest.Settle();
            Assert.False(sweep.IsMoving);
            bar.Visibility = Visibility.Visible;
            WpfTest.Settle();
            Assert.True(sweep.IsMoving);
            // It is still loaded when what it belongs to is done and hides it.
            bar.Visibility = Visibility.Collapsed;
            Assert.True(sweep.IsLoaded);
            Assert.False(sweep.IsMoving);
        }
        finally
        {
            window.Close();
        }
    });
}

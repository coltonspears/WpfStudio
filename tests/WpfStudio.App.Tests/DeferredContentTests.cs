using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class DeferredContentTests
{
    private const string Template = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <StackPanel>
            <Border Height="10" />
            <Border Height="500" Visibility="{Binding}" />
          </StackPanel>
        </DataTemplate>
        """;

    [Fact]
    public Task WhatABindingHidesIsNeverLaidOut() => WpfTest.RunAsync(() =>
    {
        var control = Control();
        Arrange(control);
        // Built, and waiting for its bindings: nothing has a size yet.
        Assert.Equal(0, control.DesiredSize.Height);

        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        Arrange(control);
        Assert.Equal(10, control.DesiredSize.Height);
        var hidden = Panel(control).Children[1];
        Assert.Equal(Visibility.Collapsed, hidden.Visibility);
        Assert.Equal(0, hidden.DesiredSize.Height);
    });

    [Fact]
    public Task NothingIsBuiltWhileItIsCollapsed() => WpfTest.RunAsync(() =>
    {
        var control = Control();
        control.Visibility = Visibility.Collapsed;
        Arrange(control);
        Assert.Equal(0, System.Windows.Media.VisualTreeHelper.GetChildrenCount(control));
    });

    private static DeferredContent Control() => new()
    {
        Content = Visibility.Collapsed,
        ContentTemplate = (DataTemplate)XamlReader.Parse(Template)
    };

    private static void Arrange(DeferredContent control)
    {
        control.Measure(new Size(200, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
    }

    private static StackPanel Panel(DependencyObject parent)
    {
        var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, 0);
        return child as StackPanel ?? Panel(child);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class GroupFoldingTests
{
    private sealed record Row(string File, int Line);

    [Fact]
    public Task AFoldedGroupStaysFoldedWhenTheRowsChange() => WpfTest.RunAsync(() =>
    {
        var template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate TargetType="GroupItem" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:b="clr-namespace:WpfStudio.App.Behaviors;assembly=WpfStudio">
              <Expander IsExpanded="True" b:GroupFolding.Name="{Binding Name}"><ItemsPresenter /></Expander>
            </ControlTemplate>
            """);
        var rows = new BulkObservableCollection<Row>();
        rows.ReplaceAll([new("A.cs", 1), new("B.cs", 1)]);
        var list = new DataGrid { ItemsSource = rows };
        list.GroupStyle.Add(new GroupStyle { ContainerStyle = new Style(typeof(GroupItem)) { Setters = { new Setter(Control.TemplateProperty, template) } } });
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(list, true);
        Interaction.SetGroupBy(list, nameof(Row.File));
        var window = new Window { Content = list, ShowInTaskbar = false, ShowActivated = false, Width = 400, Height = 300, Left = -5000 };
        window.Show();
        try
        {
            WpfTest.Settle();
            Groups()["A.cs"].IsExpanded = false;
            rows.ReplaceAll([new("A.cs", 1), new("A.cs", 2), new("C.cs", 1)]);
            WpfTest.Settle();
            var after = Groups();
            Assert.False(after["A.cs"].IsExpanded);
            Assert.True(after["C.cs"].IsExpanded);

            after["A.cs"].IsExpanded = true;
            rows.ReplaceAll([new("A.cs", 1)]);
            WpfTest.Settle();
            Assert.True(Groups()["A.cs"].IsExpanded);
        }
        finally
        {
            window.Close();
        }

        Dictionary<string, Expander> Groups() => Descendants(list).OfType<Expander>().ToDictionary(expander => (string)GroupFolding.GetName(expander)!);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }
}

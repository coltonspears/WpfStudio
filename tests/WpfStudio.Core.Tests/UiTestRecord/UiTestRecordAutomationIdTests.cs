using WpfStudio.Core.Documents;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests.UiTestRecord;

/// <summary>Add AutomationId: the attribute written on the element the running app reported, and what is refused.</summary>
public sealed class UiTestRecordAutomationIdTests
{
    private const string Path = @"C:\Shop\MainWindow.xaml";

    private static string Window(string body) =>
        "<Window x:Class=\"Shop.MainWindow\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
        + body + "\n</Window>";

    /// <summary>The edit for the element on line 2, column <paramref name="column"/>, as the running app reports its source.</summary>
    private static XamlPropertyEditResult Edit(string text, int column, string type, string id)
    {
        var located = XamlRuntimeSourceLocator.Locate(Path, text, 2, column, type, null);
        Assert.NotNull(located.Element);
        return UiTestRecordAutomationId.Create(Path, text, 3, located.Element!, "Shop", id);
    }

    [Fact]
    public void WritesTheIdOnTheReportedElementAndLeavesTheRestAsItWas()
    {
        string text = Window("  <StackPanel><Button Content=\"Save\" /><Button Content=\"Cancel\" /></StackPanel>");
        var edit = Edit(text, 15, "System.Windows.Controls.Button", "SaveButton");
        Assert.True(edit.Success, edit.Error);
        string after = WorkspaceEditTransaction.ApplyTextEdits(text, edit.Edit!.Edits);
        Assert.Equal(Window("  <StackPanel><Button Content=\"Save\" AutomationProperties.AutomationId=\"SaveButton\" /><Button Content=\"Cancel\" /></StackPanel>"), after);
        Assert.Equal(3, edit.Edit.Version);
    }

    [Fact]
    public void RefusesAnElementWrittenInATemplate()
    {
        string text = Window("  <ItemsControl><ItemsControl.ItemTemplate><DataTemplate><Button Content=\"Open\" /></DataTemplate></ItemsControl.ItemTemplate></ItemsControl>");
        var edit = Edit(text, text.Split('\n')[1].IndexOf("<Button", StringComparison.Ordinal) + 1, "System.Windows.Controls.Button", "OpenButton");
        Assert.False(edit.Success);
        Assert.Contains("template", edit.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "Enter an AutomationId.")]
    [InlineData("1Save", "Start the AutomationId with a letter.")]
    [InlineData("Save Button", "Use only letters, digits, '_', '-' and '.' in the AutomationId.")]
    [InlineData("Save\"Button", "Use only letters, digits, '_', '-' and '.' in the AutomationId.")]
    public void RefusesAnIdItCannotWrite(string id, string problem)
    {
        Assert.Equal(problem, UiTestRecordAutomationId.Problem(id));
        string text = Window("  <Button Content=\"Save\" />");
        var edit = Edit(text, 3, "System.Windows.Controls.Button", id);
        Assert.False(edit.Success);
        Assert.Equal(problem, edit.Error);
    }

    [Fact]
    public void AcceptsTheIdsItProposes()
    {
        Assert.Null(UiTestRecordAutomationId.Problem(UiTestRecordNames.ProposeAutomationId("System.Windows.Controls.Button", "Save & close")));
        Assert.Null(UiTestRecordAutomationId.Problem("Order.Total-2"));
        Assert.NotNull(UiTestRecordAutomationId.Problem(new string('A', UiTestRecordAutomationId.MaximumLength + 1)));
    }
}

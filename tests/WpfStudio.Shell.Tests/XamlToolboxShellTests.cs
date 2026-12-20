using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.XamlToolbox;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf.XamlToolbox;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

public sealed class XamlToolboxShellTests
{
    private const string Window = "<Window x:Class=\"Shop.MainWindow\"\r\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\r\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\r\n    <Grid>\r\n        <TextBlock Text=\"Hello\" />\r\n        \r\n    </Grid>\r\n</Window>\r\n";

    [Fact]
    public async Task TheOverlayFiltersAndInsertsAnElementAtTheCaretWithItsIndentation()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("MainWindow.xaml", Window);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = editor.State.Content.IndexOf("        \r\n    </Grid>", StringComparison.Ordinal) + 8;
        var palette = test.Shell.XamlToolbox;

        await test.Shell.InsertControlCommand.ExecuteAsync(null);
        Assert.True(palette.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal(XamlToolboxCatalog.All.Count, palette.Rows.Count);
        Assert.Equal("", palette.PlaceNote);

        palette.Query = "stackp";
        Assert.Equal("StackPanel", palette.Selected!.Control.Id);
        Assert.Contains("<StackPanel Orientation=\"Vertical\">", palette.Preview, StringComparison.Ordinal);
        palette.Query = "zzzz";
        Assert.Empty(palette.Rows);
        Assert.False(palette.InsertCommand.CanExecute(null));
        palette.Query = "stack";
        await palette.InsertCommand.ExecuteAsync(null);

        Assert.False(palette.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        Assert.Contains("        <TextBlock Text=\"Hello\" />\r\n        <StackPanel Orientation=\"Vertical\">\r\n            \r\n        </StackPanel>\r\n    </Grid>", editor.State.Content, StringComparison.Ordinal);
        // Without an editor on screen there is no snippet session: the first value is selected to type over.
        Assert.Equal("Vertical", editor.State.Content.Substring(editor.SelectionStart, editor.SelectionLength));

        // The entry used last leads the list the next time, and the list is kept for the user. The caret was left in the new
        // element's tag, where no element can go and the palette does not open: it moves to the empty line inside the element.
        editor.State.CaretOffset = editor.State.Content.IndexOf("            \r\n        </StackPanel>", StringComparison.Ordinal) + 12;
        await test.Shell.InsertControlCommand.ExecuteAsync(null);
        Assert.True(palette.IsOpen);
        Assert.Equal(XamlToolboxSearch.RecentGroup, palette.Rows[0].Group);
        Assert.Equal("StackPanel", palette.Rows[0].Control.Id);
        palette.CloseCommand.Execute(null);
        Assert.True(File.Exists(Path.Combine(test.Shell.DataFolder, "xaml-toolbox-recent.json")));
    }

    [Fact]
    public async Task ACaretInsideATagInsertsNothingAndSaysWhy()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("MainWindow.xaml", Window);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = editor.State.Content.IndexOf("Hello", StringComparison.Ordinal);

        await test.Shell.InsertControlCommand.ExecuteAsync(null);
        Assert.False(test.Shell.XamlToolbox.IsOpen);
        Assert.Contains("attribute value", test.Shell.Status, StringComparison.Ordinal);
        Assert.Equal(Window, editor.State.Content);

        // A caret that moves into a tag while the palette is open inserts nothing either.
        editor.State.CaretOffset = editor.State.Content.IndexOf("        \r\n    </Grid>", StringComparison.Ordinal) + 8;
        await test.Shell.InsertControlCommand.ExecuteAsync(null);
        Assert.True(test.Shell.XamlToolbox.IsOpen);
        editor.State.CaretOffset = editor.State.Content.IndexOf("<TextBlock", StringComparison.Ordinal) + 3;
        await test.Shell.XamlToolbox.InsertCommand.ExecuteAsync(null);
        Assert.Contains("start tag", test.Shell.Status, StringComparison.Ordinal);
        Assert.Equal(Window, editor.State.Content);
    }

    [Fact]
    public async Task ACSharpFileHasNoPalette()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("Customer.cs", "class Customer { }");
        await test.Shell.OpenDocumentAsync(path);
        await test.Shell.InsertControlCommand.ExecuteAsync(null);
        Assert.False(test.Shell.XamlToolbox.IsOpen);
        Assert.Equal("Open a XAML file to insert a control", test.Shell.Status);
    }

    [Fact]
    public async Task AProjectControlGetsItsXmlnsAndAOneChildParentIsNamed()
    {
        await using var workspace = new WorkspaceClient();
        const string view = "<UserControl x:Class=\"Shop.Views.OrderView\"\n             xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n    <Border>\n        <TextBlock />\n        \n    </Border>\n</UserControl>\n";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "OrderView.xaml"), view);
        using var editor = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        using var host = new Host(editor, XamlToolboxCatalog.ProjectControl("Shop.Controls", "Gauge", "Custom control"));
        var palette = new XamlToolboxViewModel(host);
        state.CaretOffset = view.IndexOf("        \n    </Border>", StringComparison.Ordinal) + 8;

        await palette.OpenAsync();
        Assert.Contains("Border takes one child", palette.PlaceNote, StringComparison.Ordinal);
        palette.Query = "gauge";
        Assert.Equal(XamlToolboxCategory.ThisProject, palette.Selected!.Control.Category);
        Assert.Equal("<controls:Gauge />", palette.Preview);
        await palette.InsertCommand.ExecuteAsync(null);

        Assert.Contains("             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n             xmlns:controls=\"clr-namespace:Shop.Controls\">", state.Content, StringComparison.Ordinal);
        Assert.Contains("        <TextBlock />\n        <controls:Gauge />\n    </Border>", state.Content, StringComparison.Ordinal);
        Assert.Contains("Border takes one child", host.Statuses[^1], StringComparison.Ordinal);
    }

    [Fact]
    public Task WithTheEditorOnScreenTheElementIsASnippetIndentedToTheCaret() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        const string view = "<Window>\n    <Grid>\n        <StackPanel></StackPanel>\n    </Grid>\n</Window>";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Snippet.xaml"), view);
        using var editor = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var surface = new EditorSurface { ViewModel = editor };
        surface.CaretOffset = view.IndexOf("</StackPanel>", StringComparison.Ordinal);
        state.CaretOffset = surface.CaretOffset;
        using var host = new Host(editor);
        var palette = new XamlToolboxViewModel(host);
        await palette.OpenAsync();
        palette.Query = "button bar";
        await palette.InsertCommand.ExecuteAsync(null);
        Assert.Contains("        <StackPanel>\n            <StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\">\n                <Button Content=\"OK\" Command=\"{Binding SaveCommand}\" IsDefault=\"True\" MinWidth=\"80\" Margin=\"0,0,8,0\" />",
            state.Content.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("            </StackPanel>\n        </StackPanel>\n    </Grid>", state.Content.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        // One undo step takes the whole element away again.
        surface.Undo();
        Assert.Equal(view, state.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
    });

    [Fact]
    public async Task NewWpfItemListsTheAddedTemplatesNextToTheirNeighbours()
    {
        await using var test = new ShellTestContext();
        var choices = test.Shell.XamlToolboxScaffoldChoices;
        Assert.Equal(11, choices.Count);
        Assert.Equal(WpfStudio.Core.Wpf.ScaffoldKind.ViewAndViewModel, choices[0].Kind);
        Assert.Equal(WpfStudio.Core.Wpf.ScaffoldKind.Window, choices[3].Kind);
        // With no project loaded nothing says the behaviors package is missing; creating the behavior checks the project file.
        Assert.All(choices, choice => Assert.True(choice.IsAvailable));
        test.Shell.IsScaffoldOpen = true;
        Assert.NotSame(choices, test.Shell.XamlToolboxScaffoldChoices);
        test.Shell.IsScaffoldOpen = false;
    }

    private sealed class Host(EditorViewModel editor, params XamlToolboxControl[] projectControls) : IXamlToolboxHost, IDisposable
    {
        public void Dispose()
        {
            if (Directory.Exists(DataDirectory)) Directory.Delete(DataDirectory, true);
        }

        public List<string> Statuses { get; } = [];
        public EditorViewModel? ActiveEditor => editor;
        public bool ShowsDocument(EditorViewModel document) => ReferenceEquals(document, editor);
        public void Activate(EditorViewModel document) { }
        public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-ShellTests-" + Guid.NewGuid().ToString("N"));
        public IReadOnlyList<XamlToolboxControl> ProjectControls(EditorViewModel document) => projectControls;
        public void ShowStatus(string status) => Statuses.Add(status);
        public void OverlayChanged() { }
        public void ReportFault(Exception fault) => throw fault;
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }
}

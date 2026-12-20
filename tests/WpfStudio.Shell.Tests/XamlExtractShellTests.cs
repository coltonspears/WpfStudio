using WpfStudio.App.Features.XamlExtract;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// WPF > Extract to UserControl in the shell: the form over the worker's plan, the name checked as it is typed, a stopping problem,
/// and the one reviewed change that creates the two files and replaces the element.
/// </summary>
public sealed class XamlExtractShellTests
{
    private static readonly XamlExtractRequest Request = new(new XamlCompletionRequest(@"C:\App\Views\OrderView.xaml", "<Grid />", 0, 3));
    private static readonly XamlExtractFolder Views = new(@"C:\App\Views", "Views", "Shop.Views", ["OrderViewModel"], ["OrderView"], "local", AddsPrefix: true);
    private static readonly XamlExtractFolder Controls = new(@"C:\App\Controls", "Controls", "Shop.Controls", [], [], "controls");

    private static XamlExtractPlan Plan(params XamlExtractProblem[] problems) =>
        new(null, "StackPanel", 12, "LinesView", [Views, Controls], ["Accent"], problems);

    private static readonly SourceLocation Place = new(@"C:\App\Views\OrderView.xaml.cs", 40, 5, 4, 9, LineText: "lines.Focus();");

    [Fact]
    public void TheFormStartsFromThePlanAndChecksTheNameAsItIsTyped()
    {
        var form = new XamlExtractViewModel(_ => Task.FromResult<string?>(null), _ => Task.CompletedTask);
        form.Open(null!, Request, Plan());

        Assert.True(form.IsOpen);
        Assert.Equal("Extract <StackPanel> to a UserControl", form.Title);
        Assert.Equal("LinesView", form.Name);
        Assert.Same(Views, form.Folder);
        Assert.Equal("Shop.Views", form.Namespace);
        Assert.Null(form.NameProblem);
        Assert.True(form.ApplyCommand.CanExecute(null));

        form.Name = "OrderView";
        Assert.Equal("Views already has a file named OrderView. Choose another name.", form.NameProblem);
        Assert.False(form.ApplyCommand.CanExecute(null));
        form.Name = "class";
        Assert.NotNull(form.NameProblem);
        form.Name = "OrderViewModel";
        Assert.Equal("Shop.Views already has a type named OrderViewModel. Choose another name.", form.NameProblem);
        form.Folder = Controls;
        Assert.Null(form.NameProblem);
        Assert.Equal("Shop.Controls", form.Namespace);
        Assert.True(form.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void WhatWillChangeFollowsTheNameTheFolderAndTheResourceChoice()
    {
        var form = new XamlExtractViewModel(_ => Task.FromResult<string?>(null), _ => Task.CompletedTask);
        form.Open(null!, Request, Plan());
        Assert.Equal(new[]
        {
            "Create LinesView.xaml in Views: a UserControl in Shop.Views that holds the <StackPanel>.",
            "Create LinesView.xaml.cs beside it, with the constructor that loads it.",
            "In OrderView.xaml, replace the <StackPanel> at line 12 with <local:LinesView />, which keeps the attributes that place it in its parent.",
            "Declare xmlns:local for Shop.Views on the root of OrderView.xaml.",
            "Copy the resource Accent into the new control."
        }, form.Changes);
        Assert.True(form.HasResources);
        form.CopyResources = false;
        form.Folder = Controls;
        Assert.Equal(3, form.Changes.Count);
        Assert.Contains("<controls:LinesView />", form.Changes[2]);
    }

    [Fact]
    public void AStoppingProblemDisablesExtractAndAResourceWarningFollowsTheCheckBox()
    {
        var form = new XamlExtractViewModel(_ => Task.FromResult<string?>(null), _ => Task.CompletedTask);
        form.Open(null!, Request, Plan(
            new("Accent is copied.", false, [], "Accent will not be found."),
            new("OrderView.xaml.cs uses lines.", true, [Place])));
        Assert.True(form.Stops);
        Assert.False(form.ApplyCommand.CanExecute(null));
        Assert.True(form.Problems[0].Stops);
        Assert.Equal("OrderView.xaml.cs, line 4", form.Problems[0].Places.Single().Where);
        Assert.Equal("lines.Focus();", form.Problems[0].Places.Single().Code);
        Assert.Equal("Accent is copied.", form.Problems[1].Message);
        form.CopyResources = false;
        Assert.Equal("Accent will not be found.", form.Problems[1].Message);
    }

    [Fact]
    public void APlaceLinkClosesTheFormAndGoesThere()
    {
        SourceLocation? went = null;
        var form = new XamlExtractViewModel(_ => Task.FromResult<string?>(null), place =>
        {
            went = place;
            return Task.CompletedTask;
        });
        form.Open(null!, Request, Plan(new XamlExtractProblem("Stops.", true, [Place])));
        form.Problems[0].Places[0].GoTo.Execute(Place);
        Assert.False(form.IsOpen);
        Assert.Same(Place, went);
    }

    [Fact]
    public async Task AWorkerRefusalStaysInTheOpenFormAndAChangedNameClearsIt()
    {
        XamlExtractViewModel? submitted = null;
        var form = new XamlExtractViewModel(sent =>
        {
            submitted = sent;
            return Task.FromResult<string?>("LinesView.xaml already exists.");
        }, _ => Task.CompletedTask);
        form.Open(null!, Request, Plan());
        await form.ApplyCommand.ExecuteAsync(null);
        Assert.Same(form, submitted);
        Assert.True(form.IsOpen);
        Assert.Equal("LinesView.xaml already exists.", form.Error);
        form.Name = "LineListView";
        Assert.Equal("", form.Error);
    }

    // ------------------------------------------------------------------ With the language worker

    private const string Markup = """
        <UserControl x:Class="Fixture.OrderView"
                     xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <Grid>
                <StackPanel x:Name="lines" Grid.Row="1">
                    <TextBlock Text="{Binding Title}" />
                </StackPanel>
                <Button Click="OnSave" Content="Save" />
            </Grid>
        </UserControl>
        """;

    private const string Code = """
        namespace Fixture;

        public partial class OrderView : System.Windows.Controls.UserControl
        {
            private void OnSave(object sender, System.Windows.RoutedEventArgs e) { }
        }
        """;

    private static async Task<(string View, string Text)> LoadAsync(ShellTestContext test)
    {
        string project = await test.CreateFileAsync("Fixture.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup></Project>");
        string text = Markup.Replace("\r\n", "\n", StringComparison.Ordinal);
        string view = Path.GetFullPath(await test.CreateFileAsync("OrderView.xaml", text));
        await test.CreateFileAsync("OrderView.xaml.cs", Code.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore, "Release"))).ExitCode);
        await test.Workspace.LoadAsync(new(project, "Release"));
        await test.Shell.OpenDocumentAsync(view);
        return (view, text);
    }

    private static async Task PreviewReadyAsync(ShellTestContext test, Task operation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (!test.Shell.IsPreviewOpen && !operation.IsCompleted) await Task.Delay(10, timeout.Token);
        Assert.True(test.Shell.IsPreviewOpen, test.Shell.Status + " " + test.Shell.XamlExtract.Error + string.Join("\n", test.Dialogs.Errors));
    }

    [Fact]
    public async Task ExtractOpensOnTheElementAtTheCaretAndAppliesOneReviewedChangeWithOneUndo()
    {
        await using var test = new ShellTestContext();
        var (view, text) = await LoadAsync(test);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = text.IndexOf("<StackPanel", StringComparison.Ordinal) + 3;

        await test.Shell.ExtractUserControlCommand.ExecuteAsync(null);
        var form = test.Shell.XamlExtract;
        Assert.True(form.IsOpen, test.Shell.Status);
        Assert.Equal("StackPanel", form.Plan!.Element);
        Assert.Equal("LinesView", form.Name);
        Assert.Equal("Fixture", form.Namespace);
        Assert.False(form.Stops);
        form.Name = "OrderView";
        Assert.NotNull(form.NameProblem);
        form.Name = "LinesView";
        Assert.True(form.ApplyCommand.CanExecute(null));

        Task applying = form.ApplyCommand.ExecuteAsync(null);
        await PreviewReadyAsync(test, applying);
        var created = Path.Combine(Path.GetDirectoryName(view)!, "LinesView.xaml");
        Assert.Equal(3, test.Shell.ChangeReview.Changes.Count);
        Assert.Equal(2, test.Shell.ChangeReview.Changes.Count(change => change.Before.Length == 0));
        Assert.Contains(test.Shell.ChangeReview.Changes, change => Path.GetFullPath(change.Path) == created);
        Assert.Contains(test.Shell.ChangeReview.Changes, change => Path.GetFullPath(change.Path) == created + ".cs");
        Assert.Equal(text, editor.State.Content);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await applying;

        Assert.Contains("<local:LinesView x:Name=\"lines\" Grid.Row=\"1\" />", editor.State.Content);
        Assert.Contains("xmlns:local=\"clr-namespace:Fixture\"", editor.State.Content);
        Assert.Contains("<UserControl x:Class=\"Fixture.LinesView\"", test.Store.Find(created)!.Content);
        Assert.Contains("public partial class LinesView : UserControl", test.Store.Find(created + ".cs")!.Content);
        Assert.False(File.Exists(created));
        Assert.Same(editor, test.Shell.ActiveDocument);
        Assert.Equal(text, await File.ReadAllTextAsync(view));

        // The view's edit and the new files are one change, taken back together.
        await test.Shell.UndoWorkspaceEditCommand.ExecuteAsync(null);
        Assert.Equal(text, editor.State.Content);
        Assert.Null(test.Store.Find(created));
        Assert.Empty(test.Dialogs.Errors);
    }

    [Fact]
    public async Task AHandlerInsideStopsTheExtractionAndNamesTheHandler()
    {
        await using var test = new ShellTestContext();
        var (_, text) = await LoadAsync(test);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = text.IndexOf("<Button", StringComparison.Ordinal) + 2;

        await test.Shell.ExtractUserControlCommand.ExecuteAsync(null);
        var form = test.Shell.XamlExtract;
        Assert.True(form.IsOpen, test.Shell.Status);
        Assert.True(form.Stops);
        Assert.False(form.ApplyCommand.CanExecute(null));
        var problem = Assert.Single(form.Problems, row => row.Stops);
        Assert.StartsWith("Click=\"OnSave\" calls OnSave", problem.Message);
        Assert.Contains(problem.Places, place => place.Location.Path.EndsWith("OrderView.xaml.cs", StringComparison.OrdinalIgnoreCase));
        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
    }

    [Fact]
    public async Task OutsideXamlOnlyTheStatusBarSaysWhy()
    {
        await using var test = new ShellTestContext();
        string code = await test.CreateFileAsync("OrderView.xaml.cs", Code);
        await test.Shell.OpenDocumentAsync(code);
        await test.Shell.ExtractUserControlCommand.ExecuteAsync(null);
        Assert.Equal("Open a XAML view and put the caret on the element to extract to a UserControl.", test.Shell.Status);
        Assert.False(test.Shell.XamlExtract.IsOpen);
    }
}

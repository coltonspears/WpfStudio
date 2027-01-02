using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The automation model (EnvDTE), which most extensions are written against.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class AutomationTests(UiThread ui)
{
    [Fact]
    public Task SolutionListsItsProjectsAndFiles() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show(@"Views\Main.cs", "Program.cs");
        var dte = host.Service<SDTE, DTE2>();

        Assert.True(dte.Solution.IsOpen);
        Assert.Equal(["App", "Library"], dte.Solution.Projects.Cast<Project>().Select(project => project.Name));
        var app = dte.Solution.Item(1);
        Assert.Equal(["Views", "Program.cs"], app.ProjectItems.Cast<ProjectItem>().Select(item => item.Name));
        var main = app.ProjectItems.Item("Views").ProjectItems.Item(1);
        Assert.Equal(host.Workspace.PathOf("App", "Views", "Main.cs"), main.get_FileNames(1));
        Assert.Same(main, dte.Solution.FindProjectItem("Main.cs"));
        Assert.Same(app, main.ContainingProject);
        Assert.Equal("Own", app.Properties.Item("RootNamespace").Value);
        Assert.Equal(@"bin\Debug\net10.0\", app.ConfigurationManager.ActiveConfiguration.Properties.Item("OutputPath").Value);
        Assert.Same(app, ((object[])dte.ActiveSolutionProjects)[0]);
    });

    [Fact]
    public Task FileIsAddedToTheProject() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("Program.cs");
        var dte = host.Service<SDTE, DTE2>();
        var seen = new List<string>();
        ((Events2)dte.Events).ProjectItemsEvents.ItemAdded += item => seen.Add(item.Name);
        var outside = host.Workspace.PathOf("New.cs");
        await File.WriteAllTextAsync(outside, "");

        var added = dte.Solution.Item(1).ProjectItems.AddFromFile(outside);
        dte.Solution.FindProjectItem("Program.cs").Remove();

        Assert.Null(added);
        Assert.Equal(["New.cs"], dte.Solution.Item(1).ProjectItems.Cast<ProjectItem>().Select(item => item.Name));
        Assert.Equal(["New.cs"], seen);
        Assert.True(File.Exists(host.Workspace.PathOf("App", "Program.cs")));
    });

    [Fact]
    public Task SelectionEditsTheActiveDocument() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var dte = host.Service<SDTE, DTE2>();

        dte.ItemOperations.OpenFile(host.Workspace.PathOf("App", "A.cs"));
        var selection = (TextSelection)dte.ActiveDocument.Selection;
        selection.MoveToLineAndOffset(2, 7);
        selection.WordRight(true);
        Assert.Equal("Sample", selection.Text);
        selection.Text = "Other";

        Assert.Equal("// A.cs\r\nclass Other\r\n{\r\n}\r\n", host.Workspace.Active?.Text);
        Assert.Equal((2, 12), (selection.ActivePoint.Line, selection.ActivePoint.LineCharOffset));
        Assert.False(dte.ActiveDocument.Saved);
        dte.ActiveDocument.Save();
        Assert.True(dte.ActiveDocument.Saved);
    });

    [Fact]
    public Task EditPointsCountLineEndsAsOneAndFollowTheText() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var dte = host.Service<SDTE, DTE2>();
        dte.ItemOperations.OpenFile(host.Workspace.PathOf("App", "A.cs"));
        var text = (TextDocument)dte.ActiveDocument.Object("TextDocument");

        var end = text.EndPoint;
        var second = text.CreateEditPoint();
        second.MoveToLineAndOffset(2, 1);
        Assert.Equal(9, second.AbsoluteCharOffset);
        Assert.Equal("class Sample", second.GetLines(2, 3));
        Assert.Equal("class", second.GetText(5));
        text.CreateEditPoint().Insert("// New\r\n");

        Assert.Equal(3, second.Line);
        Assert.True(end.AtEndOfDocument);
        Assert.Equal("// New\r\n// A.cs\r\nclass Sample\r\n{\r\n}\r\n", text.CreateEditPoint().GetText(end));
        Assert.True(text.ReplaceText("sample", "Done"));
        Assert.Contains("class Done", host.Workspace.Active?.Text, StringComparison.Ordinal);
    });

    /// <summary>
    /// The numbers are those of Visual Studio (vsFindOptions), so they stand here as numbers.
    /// </summary>
    /// <param name="pattern">What is looked for.</param>
    /// <param name="options">2 for whole words, 4 for the same case, 8 for a regular expression.</param>
    /// <param name="isFound">Whether it is there.</param>
    [Theory]
    [InlineData("sample", 0, true)]
    [InlineData("sample", 4, false)]
    [InlineData("samp", 2, false)]
    [InlineData("sample", 2, true)]
    [InlineData("S.mple", 8, true)]
    [InlineData("S.mple", 0, false)]
    public Task TextIsFoundAsTheOptionsSay(string pattern, int options, bool isFound) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var dte = host.Service<SDTE, DTE2>();
        dte.ItemOperations.OpenFile(host.Workspace.PathOf("App", "A.cs"));
        var selection = (TextSelection)dte.ActiveDocument.Selection;
        selection.StartOfDocument();

        Assert.Equal(isFound, selection.FindText(pattern, options));
    });

    [Fact]
    public Task BuildIsWaitedForAndRaisesItsEvents() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var dte = host.Service<SDTE, DTE2>();
        var seen = new List<string>();
        var events = dte.Events.BuildEvents;
        events.OnBuildBegin += (scope, action) => seen.Add($"{scope} {action}");
        events.OnBuildDone += (_, _) => seen.Add("done");

        dte.Solution.SolutionBuild.Build(WaitForBuildToFinish: true);

        Assert.Equal(["vsBuildScopeSolution vsBuildActionBuild", "done"], seen);
        Assert.Equal(vsBuildState.vsBuildStateDone, dte.Solution.SolutionBuild.BuildState);
        Assert.Equal(0, dte.Solution.SolutionBuild.LastBuildInfo);
        Assert.Equal([@"App\App.csproj"], (object[])dte.Solution.SolutionBuild.StartupProjects);
    });

    [Fact]
    public Task CommandsRunByName() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var dte = host.Service<SDTE, DTE2>();

        dte.ExecuteCommand("File.SaveAll");

        Assert.Contains("run File.SaveAll", host.Ide.Calls);
        Assert.Throws<ArgumentException>(() => dte.ExecuteCommand("File.Nothing"));
        Assert.Equal(224, dte.Commands.Item("File.SaveAll").ID);
        Assert.Same(dte.Commands, dte.Commands.Item("File.SaveAll").Collection);
    });

    [Fact]
    public Task OutputAndErrorsAreReached() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var dte = host.Service<SDTE, DTE2>();
        host.Workspace.Set("compiler", [new(WpfStudio.Extensibility.Ide.Problems.ProblemSeverity.Error, "Bad") { File = "A.cs", Line = 3, Column = 1 }]);

        dte.ToolWindows.OutputWindow.OutputWindowPanes.Add("Mine").OutputString("one\n");
        dte.StatusBar.Text = "Working";

        Assert.Equal("one\n", host.Ide.Outputs["Mine"]);
        Assert.Equal("Working", host.Ide.Text);
        var error = dte.ToolWindows.ErrorList.ErrorItems.Item(1);
        Assert.Equal(("Bad", vsBuildErrorLevel.vsBuildErrorLevelHigh, 3), (error.Description, error.ErrorLevel, error.Line));
    });
}

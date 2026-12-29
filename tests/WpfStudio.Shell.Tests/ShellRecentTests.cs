using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>The shell's ways back to recent work, and from a copied stack trace to the code it names.</summary>
public sealed class ShellRecentTests
{
    [Fact]
    public async Task RecentFilesAndTheLastEditLeadBackToEarlierWork()
    {
        await using var test = new ShellTestContext();
        string first = await test.CreateFileAsync("First.txt", "one\ntwo\n"), second = await test.CreateFileAsync("Second.txt", "three\nfour\n"), gone = await test.CreateFileAsync("Gone.txt", "x");
        await test.Shell.LastEditCommand.ExecuteAsync(null);
        Assert.Equal("Nothing has been edited yet", test.Shell.Status);

        await test.Shell.OpenDocumentAsync(first);
        var edited = test.Shell.ActiveDocument!;
        edited.ReportCaret(2, 1, 4);
        edited.State.Content = "one\n2two\n";
        await test.Shell.OpenDocumentAsync(gone);
        await test.Shell.CloseDocumentAsync(test.Shell.ActiveDocument!);
        File.Delete(gone);
        await test.Shell.OpenDocumentAsync(second);

        var palette = test.Shell.Palette;
        test.Shell.ShowRecentFilesCommand.Execute(null);
        Assert.Equal(PaletteMode.Recent, palette.Mode);
        Assert.Equal(["First.txt"], palette.Results.Select(entry => entry.Label)); // Not the one in front, nor the deleted one.
        palette.CloseCommand.Execute(null);

        await test.Shell.LastEditCommand.ExecuteAsync(null);
        Assert.Same(edited, test.Shell.ActiveDocument);
        Assert.Equal(4, edited.State.CaretOffset);
        await test.Shell.NavigateBackCommand.ExecuteAsync(null);
        Assert.Equal(second, test.Shell.ActiveDocument!.State.Path);

        test.Shell.NextIssueCommand.Execute(null);
        Assert.Equal("No problems in Second.txt", test.Shell.Status);
        await test.Shell.NextErrorCommand.ExecuteAsync(null);
        Assert.Equal("No errors in the workspace", test.Shell.Status);
    }

    [Fact]
    public async Task TheNextErrorOpensTheFileItIsInAndMarksItsRow()
    {
        await using var test = new ShellTestContext();
        string first = await test.CreateFileAsync("First.txt", "one\ntwo\n"), second = await test.CreateFileAsync("Second.txt", "three\nfour\n");
        await test.Shell.OpenDocumentAsync(second);
        await test.Shell.OpenDocumentAsync(first);
        test.Shell.Diagnostics.Add(new("A1", "First of them", "Error", first, 1, 1, 0, 1));
        test.Shell.Diagnostics.Add(new("B2", "Second of them", "Error", second, 2, 3, 0, 1));
        test.Shell.Problems.Refresh();
        test.Shell.ActiveDocument!.Navigate(0);

        await test.Shell.NextErrorCommand.ExecuteAsync(null);

        var reached = test.Shell.ActiveDocument.State;
        Assert.Equal((second, 2, 3), (reached.Path, reached.CaretLine, reached.CaretColumn));
        Assert.Equal("Error 2 of 2: Second of them", test.Shell.Status);
        Assert.Equal("B2", test.Shell.Problems.Selected?.Id);
    }

    [Fact]
    public async Task ACopiedStackTraceOpensTheCodeItNames()
    {
        await using var test = new ShellTestContext();
        var project = await test.CreateFileAsync("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var cart = await test.CreateFileAsync("Shop/Models/Cart.cs", "namespace Shop;\npublic class Cart\n{\n    public int Total()\n    {\n        return new Store<int>().Count;\n    }\n}\n");
        var store = await test.CreateFileAsync("Shop/Store.cs", "namespace Shop;\npublic class Store<T>\n{\n    public int Count => 1;\n}\npublic class Other { public int Total() => 2; }\n");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await test.Shell.LoadWorkspaceAsync(project);

        await test.Shell.OpenStackTraceCommand.ExecuteAsync(null);
        Assert.Contains("Copy a stack trace first", test.Shell.Status);
        test.Desktop.ClipboardText = "nothing of the kind";
        await test.Shell.OpenStackTraceCommand.ExecuteAsync(null);
        Assert.Contains("no .NET stack trace", test.Shell.Status);

        // From a build server: its paths are not here, one call has no path at all, and one is in a library.
        test.Desktop.ClipboardText = """
            System.InvalidOperationException: Empty
               at System.Linq.ThrowHelper.ThrowNoElementsException()
               at Shop.Store`1.get_Count()
               at Shop.Cart.Total() in /home/ci/build/Shop/Models/Cart.cs:line 6
            """;
        await test.Shell.OpenStackTraceCommand.ExecuteAsync(null);
        Assert.Equal([(Path.GetFullPath(store), 4, "#2  Shop.Store.Count"), (Path.GetFullPath(cart), 6, "#3  Shop.Cart.Total")], test.Shell.SearchResults.Select(result => (result.Path, result.Line, result.Text)));
        Assert.Equal("System.InvalidOperationException: Empty · 2 calls in this solution (1 elsewhere), in 2 files", test.Shell.SearchResultsTitle);
        Assert.Equal(Path.GetFullPath(store), test.Shell.ActiveDocument!.State.Path);
    }
}

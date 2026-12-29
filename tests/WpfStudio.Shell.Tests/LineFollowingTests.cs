using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>Breakpoints and bookmarks stay with their lines through edits, and with their file when it is renamed.</summary>
public sealed class LineFollowingTests
{
    private const string Text = "class Order\n{\n    int A() => 1;\n    int B() => 2;\n}\n";

    [Fact]
    public async Task ABreakpointMovesWithItsLineAndBackWhenTheEditIsNotSaved()
    {
        await using var context = new ShellTestContext();
        var shell = context.Shell;
        var path = Path.GetFullPath(await context.CreateFileAsync("Order.cs", Text));
        await shell.OpenDocumentAsync(path);
        var tab = Assert.Single(shell.Documents);
        await shell.Debugger.ToggleBreakpointAsync(path, 4);
        Assert.Equal([4], tab.BreakpointLines);

        tab.State.Content = Text.Replace("{\n", "{\n    // One more.\n    int C() => 3;\n", StringComparison.Ordinal);
        Assert.Equal([6], tab.BreakpointLines);
        Assert.Equal(6, Assert.Single(tab.BreakpointMarkers).Line);
        Assert.Equal(6, Assert.Single(shell.Debugger.Breakpoints).Line);
        // Typing within the line leaves it where it is.
        tab.State.Content = tab.State.Content.Replace("=> 2", "=> 22", StringComparison.Ordinal);
        Assert.Equal([6], tab.BreakpointLines);

        Assert.True(await shell.DocumentSessions.CloseDocumentAsync(tab, discardChanges: true));
        Assert.Equal(4, Assert.Single(shell.Debugger.Breakpoints).Line);
        await shell.OpenDocumentAsync(path);
        Assert.Equal([4], Assert.Single(shell.Documents).BreakpointLines);
    }

    [Fact]
    public async Task BreakpointsAndBookmarksGoWithARenamedFileAndItsUnsavedText()
    {
        await using var context = new ShellTestContext();
        var shell = context.Shell;
        var path = Path.GetFullPath(await context.CreateFileAsync("Order.cs", Text));
        await shell.OpenDocumentAsync(path);
        var tab = Assert.Single(shell.Documents);
        await shell.Debugger.ToggleBreakpointAsync(path, 4);
        shell.Bookmarks.Toggle(path, 3, "int A() => 1;");
        tab.State.Content = "// Mine.\n" + Text;

        var moved = Path.Combine(Path.GetDirectoryName(path)!, "Invoice.cs");
        File.Move(path, moved);
        await ((ISolutionExplorerFileHost)shell).FollowMovesAsync([new FileMove(path, moved, false)]);
        var followed = Assert.Single(shell.Documents);
        Assert.Equal(moved, followed.State.Path, ignoreCase: true);
        Assert.Equal([5], followed.BreakpointLines);
        Assert.Equal([4], followed.BookmarkLines);
        Assert.Equal((moved, 4, "int A() => 1;"), (shell.Bookmarks.Items[0].Path, shell.Bookmarks.Items[0].Line, shell.Bookmarks.Items[0].LineText));
    }
}

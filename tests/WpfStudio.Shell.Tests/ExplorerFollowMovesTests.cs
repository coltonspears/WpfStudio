using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>A tab follows its file to a new path with its unsaved text, and keeps that text when the new path cannot be opened.</summary>
public sealed class ExplorerFollowMovesTests
{
    [Fact]
    public async Task AnUnsavedTabStaysWhenItsMovedFileCannotBeOpened()
    {
        await using var context = new ShellTestContext();
        var shell = context.Shell;
        var host = (ISolutionExplorerFileHost)shell;
        var order = Path.GetFullPath(await context.CreateFileAsync("Models/Order.cs", "class Order { }\n"));
        var moved = Path.Combine(Path.GetDirectoryName(order)!, "Invoice.cs");
        await shell.OpenDocumentAsync(order);
        var tab = Assert.Single(shell.Documents);
        tab.State.Content = "class Order { int unsaved; }\n";
        File.Move(order, moved);

        // Another program holds the file, so it cannot be read at its new path.
        using (new FileStream(moved, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(() => host.FollowMovesAsync([new FileMove(order, moved, false)]));
        Assert.Same(tab, Assert.Single(shell.Documents));
        Assert.Equal("class Order { int unsaved; }\n", tab.State.Content);

        await host.FollowMovesAsync([new FileMove(order, moved, false)]);
        var followed = Assert.Single(shell.Documents);
        Assert.Equal(moved, followed.State.Path, ignoreCase: true);
        Assert.Equal("class Order { int unsaved; }\n", followed.State.Content);
    }
}

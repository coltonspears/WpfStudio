using WpfStudio.App.Features.Documents;
using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

public sealed class PreviewTabTests
{
    [Fact]
    public async Task TheNextFileClickedTakesThePreviewTab()
    {
        await using var test = new ShellTestContext();
        var (first, second, kept) = await FilesAsync(test);
        await test.Shell.OpenDocumentAsync(kept);

        await ClickAsync(test, first);
        Assert.Equal([(kept, false), (first, true)], Tabs(test));
        await ClickAsync(test, second);
        Assert.Equal([(kept, false), (second, true)], Tabs(test));
        Assert.Equal(second, test.Shell.ActiveDocument!.State.Path);

        // A file with a tab of its own only comes to the front, and the preview stays for the next look.
        await ClickAsync(test, kept);
        Assert.Equal([(kept, false), (second, true)], Tabs(test));
        Assert.Equal(kept, test.Shell.ActiveDocument!.State.Path);

        // A look at a file is not a tab to bring back.
        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        Assert.Equal("No closed tab to reopen", test.Shell.Status);
    }

    [Fact]
    public async Task EditingOpeningPinningOrKeepingAPreviewMakesItATabLikeTheOthers()
    {
        await using var test = new ShellTestContext();
        var (first, second, third) = await FilesAsync(test);

        await ClickAsync(test, first);
        test.Shell.ActiveDocument!.State.Content += "// edited";
        await ClickAsync(test, second);
        await test.Shell.OpenDocumentAsync(second);
        await ClickAsync(test, third);
        await test.Shell.TogglePinTabCommand.ExecuteAsync(test.Shell.ActiveDocument);
        Assert.All(Tabs(test), tab => Assert.False(tab.IsPreview));
        Assert.Equal(3, test.Shell.Documents.Count);

        var fourth = await test.CreateFileAsync("Fourth.cs", "class Fourth { }");
        await ClickAsync(test, fourth);
        Assert.True(test.Shell.ActiveDocument!.IsPreview);
        test.Shell.KeepTabCommand.Execute(test.Shell.ActiveDocument);
        Assert.False(test.Shell.ActiveDocument!.IsPreview);
        Assert.Empty(test.Dialogs.Errors);
    }

    [Fact]
    public async Task OnlyTheLastOfSeveralQuickClicksOpensATab()
    {
        await using var test = new ShellTestContext();
        var (first, second, third) = await FilesAsync(test);
        await Task.WhenAll(ClickAsync(test, first), ClickAsync(test, second), ClickAsync(test, third));
        var tab = Assert.Single(test.Shell.Documents);
        Assert.Equal(third, tab.State.Path);
        Assert.True(tab.IsPreview);
    }

    [Fact]
    public Task ADoubleClickOnAFileBeingReadOpensIt() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (first, second, _) = await FilesAsync(test);
        await Task.WhenAll(ClickAsync(test, first), ClickAsync(test, first), test.Shell.OpenDocumentAsync(first));
        var tab = Assert.Single(test.Shell.Documents);
        Assert.False(tab.IsPreview);
        Assert.Same(tab.State, test.Store.Find(first));

        // The first of these looks is over before the last one has read the file.
        await Task.WhenAll(ClickAsync(test, second), ClickAsync(test, first), ClickAsync(test, second));
        Assert.All(test.Shell.Documents, document => Assert.Same(document.State, test.Store.Find(document.State.Path)));
    });

    [Fact]
    public async Task AFileThatChangesOnDiskIsStillOnlyLookedAt()
    {
        await using var test = new ShellTestContext();
        var (first, _, _) = await FilesAsync(test);
        await ClickAsync(test, first);
        await File.WriteAllTextAsync(first, "class First { int more; }");
        await test.Store.ReloadAsync(test.Shell.ActiveDocument!.State);
        Assert.Equal("class First { int more; }", test.Shell.ActiveDocument.State.Content);
        Assert.False(test.Shell.ActiveDocument.State.IsDirty);
        Assert.True(test.Shell.ActiveDocument.IsPreview);
    }

    [Fact]
    public async Task AClickOpensNothingUnlessItIsAskedFor()
    {
        await using var test = new ShellTestContext();
        var (first, _, _) = await FilesAsync(test);
        test.Shell.Editor.PreviewOnClick = false;
        await ClickAsync(test, first);
        Assert.Empty(test.Shell.Documents);
    }

    private static async Task<(string First, string Second, string Third)> FilesAsync(ShellTestContext test)
    {
        test.Shell.Editor.PreviewOnClick = true;
        return (await test.CreateFileAsync("First.cs", "class First { }"), await test.CreateFileAsync("Second.cs", "class Second { }"), await test.CreateFileAsync("Third.cs", "class Third { }"));
    }

    /// <summary>As the tree does it, which passes over a click that the command does not take.</summary>
    private static Task ClickAsync(ShellTestContext test, string path)
    {
        var node = new ExplorerNode(Path.GetFileName(path), path, isFolder: false);
        return test.Shell.PreviewNodeCommand.CanExecute(node) ? test.Shell.PreviewNodeCommand.ExecuteAsync(node) : Task.CompletedTask;
    }

    private static (string Path, bool IsPreview)[] Tabs(ShellTestContext test) => [.. test.Shell.Documents.Select(document => (document.State.Path, ((IDocumentTab)document).IsPreview))];
}

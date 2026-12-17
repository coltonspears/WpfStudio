using WpfStudio.App.Features.Workbench;

namespace WpfStudio.Shell.Tests;

/// <summary>The tab menu's commands, Reopen closed tab, Recent locations and the shell's side of the navigation bar and Peek Definition.</summary>
public sealed class NavigationAndTabsTests
{
    private static async Task<List<string>> OpenAsync(ShellTestContext test, params string[] names)
    {
        var paths = new List<string>();
        foreach (var name in names)
        {
            var path = Path.GetFullPath(await test.CreateFileAsync(name, $"class {Path.GetFileNameWithoutExtension(name)}\n{{\n    int value;\n}}\n"));
            paths.Add(path);
            await test.Shell.OpenDocumentAsync(path);
        }
        return paths;
    }

    private static string[] Names(ShellTestContext test) => test.Shell.Documents.Select(document => Path.GetFileName(document.State.Path)).ToArray();

    [Fact]
    public async Task PinnedTabsComeFirstAndStayOpenWhenTabsAreClosedTogether()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "A.cs", "B.cs", "C.cs", "D.cs");

        await test.Shell.TogglePinTabCommand.ExecuteAsync(test.Shell.Documents[2]);
        Assert.Equal(["C.cs", "A.cs", "B.cs", "D.cs"], Names(test));
        Assert.True(test.Shell.Documents[0].IsPinned);

        test.Shell.ActiveDocument = test.Shell.Documents[1];
        await test.Shell.CloseOtherDocumentsCommand.ExecuteAsync(null);
        Assert.Equal(["C.cs", "A.cs"], Names(test));

        await test.Shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        Assert.Equal(["C.cs"], Names(test));

        await test.Shell.TogglePinTabCommand.ExecuteAsync(null);
        Assert.False(test.Shell.Documents[0].IsPinned);
        await test.Shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        Assert.Empty(test.Shell.Documents);
    }

    [Fact]
    public async Task ATabMenuCommandActsOnItsTabAndNotOnTheActiveOne()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "A.cs", "B.cs", "C.cs", "D.cs");
        test.Shell.ActiveDocument = test.Shell.Documents[3];

        await test.Shell.CloseDocumentsToRightCommand.ExecuteAsync(test.Shell.Documents[1]);

        Assert.Equal(["A.cs", "B.cs"], Names(test));
    }

    [Fact]
    public async Task ReopenClosedTabBringsBackTheLastTabWithItsCaretAndPin()
    {
        await using var test = new ShellTestContext();
        var paths = await OpenAsync(test, "A.cs", "B.cs", "C.cs");
        var b = test.Shell.Documents[1];
        b.Navigate(12);
        await test.Shell.TogglePinTabCommand.ExecuteAsync(b);
        await test.Shell.CloseDocumentAsync(b);
        await test.Shell.CloseDocumentAsync(test.Shell.Documents.Single(document => document.State.Path == paths[2]));

        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        Assert.Equal(paths[2], test.Shell.ActiveDocument!.State.Path);

        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        var reopened = test.Shell.ActiveDocument!;
        Assert.Equal(paths[1], reopened.State.Path);
        Assert.Equal(12, reopened.State.CaretOffset);
        Assert.True(reopened.IsPinned);
        Assert.Same(reopened, test.Shell.Documents[0]);

        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        Assert.Equal("No closed tab to reopen", test.Shell.Status);
    }

    [Fact]
    public async Task ReopenClosedTabSkipsFilesThatAreGone()
    {
        await using var test = new ShellTestContext();
        var paths = await OpenAsync(test, "A.cs", "B.cs");
        await test.Shell.CloseDocumentAsync(test.Shell.Documents[0]);
        await test.Shell.CloseDocumentAsync(test.Shell.Documents[0]);
        File.Delete(paths[1]);

        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);

        Assert.Equal(paths[0], Assert.Single(test.Shell.Documents).State.Path);
    }

    [Fact]
    public async Task TabPathsAreCopiedAndRevealed()
    {
        await using var test = new ShellTestContext();
        var paths = await OpenAsync(test, "A.cs");

        test.Shell.CopyTabPathCommand.Execute(null);
        test.Shell.CopyTabRelativePathCommand.Execute(test.Shell.Documents[0]);
        test.Shell.RevealTabCommand.Execute(null);

        // Without a solution there is no folder to be relative to, so the relative path is the full one.
        Assert.Equal([paths[0], paths[0]], test.Desktop.Copied);
        Assert.Equal(paths[0], Assert.Single(test.Desktop.Revealed));
    }

    [Fact]
    public async Task RecentLocationsListPlacesAcrossFilesWithTheirCode()
    {
        await using var test = new ShellTestContext();
        var paths = await OpenAsync(test, "A.cs", "B.cs");
        var a = test.Shell.Documents[0];
        test.Shell.ActiveDocument = a;
        a.Navigate(a.State.Content.IndexOf("int", StringComparison.Ordinal));
        await test.Shell.NavigateAsync(paths[1], 1, 1);
        test.Store.Find(paths[1])!.Content = "// added\n" + test.Store.Find(paths[1])!.Content;

        test.Shell.ShowRecentLocationsCommand.Execute(null);

        Assert.True(test.Shell.Palette.IsOpen);
        Assert.Equal(PaletteMode.Locations, test.Shell.Palette.Mode);
        var entries = test.Shell.Palette.Results.ToArray();
        Assert.Equal(["B.cs:1", "A.cs:3"], entries.Select(entry => entry.Label));
        Assert.Equal(["Edited", "Visited"], entries.Select(entry => entry.Category));
        Assert.Equal("int value;\n}", entries[1].Preview);

        test.Shell.Palette.Query = "value";
        Assert.Equal("A.cs:3", Assert.Single(test.Shell.Palette.Results).Label);
    }

    [Fact]
    public async Task WithoutANavigationBarTheMemberListIsTheFileStructure()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "A.cs");

        test.Shell.OpenMemberListCommand.Execute(null);

        Assert.True(test.Shell.Palette.IsOpen);
        Assert.Equal(PaletteMode.Outline, test.Shell.Palette.Mode);
    }

    [Fact]
    public async Task PeekDefinitionSaysWhereItDoesNotWork()
    {
        await using var test = new ShellTestContext();
        var path = Path.GetFullPath(await test.CreateFileAsync("notes.txt", "Some notes"));
        await test.Shell.OpenDocumentAsync(path);

        await test.Shell.PeekDefinitionCommand.ExecuteAsync(null);

        Assert.Null(test.Shell.ActiveDocument!.Peek);
        Assert.Equal("Peek definition works in C# and XAML files", test.Shell.Status);
    }

    [Fact]
    public async Task ThePaletteOffersTheNewCommandsWithTheirShortcuts()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "A.cs");

        // The command list is long; each is looked up by name, as typing it would.
        string ShortcutOf(string label)
        {
            test.Shell.Palette.OpenCommands("> " + label);
            return test.Shell.Palette.Results.First(entry => entry.Label == label).Shortcut;
        }

        Assert.Equal("Alt+F12", ShortcutOf("Peek definition"));
        Assert.Equal("Alt+M", ShortcutOf("Members of this type…"));
        Assert.Equal("Ctrl+Shift+,", ShortcutOf("Recent locations…"));
        Assert.Equal("Alt+Shift+T", ShortcutOf("Reopen closed tab"));
        Assert.Equal("", ShortcutOf("Pin tab"));
    }
}

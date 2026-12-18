using WpfStudio.App.Features.Documents;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Session;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The tabs a workspace had come back when it opens, per Git branch. The workspace is set directly, as a load would set it once its
/// worker is up, so no language worker starts; the branch is read from a HEAD file the test writes, and checked without waiting for
/// the file watcher.
/// </summary>
public sealed class SessionRestoreShellTests
{
    private const string Text = "class C\n{\n    int first;\n    int second;\n}\n";

    private static WorkspaceSnapshot Snapshot(string path) => new(path, "test", [], []);

    private static string[] Names(ShellTestContext test) => test.Shell.Documents.Select(document => Path.GetFileName(document.State.Path)).ToArray();

    /// <summary>Every tab, images among the editors, in the order of the tabs.</summary>
    private static string[] TabNames(ShellTestContext test) => test.Shell.OpenTabs.Select(tab => Path.GetFileName(tab.ContentId)).ToArray();

    private static async Task<string> OpenImageAsync(ShellTestContext test, string name, int width = 12)
    {
        var path = ImageDocumentTests.WriteImage(test, name, width, 12);
        await test.Shell.OpenDocumentAsync(path);
        return path;
    }

    private static async Task<string> OpenWorkspaceAsync(ShellTestContext test, string? branch = null)
    {
        if (branch is not null) await WriteHeadAsync(test, branch);
        var workspace = Path.GetFullPath(await test.CreateFileAsync("App.sln", ""));
        test.Shell.Workspace = Snapshot(workspace);
        await test.Shell.Session.Restoring;
        return workspace;
    }

    private static Task WriteHeadAsync(ShellTestContext test, string branch) => test.CreateFileAsync(Path.Combine(".git", "HEAD"), "ref: refs/heads/" + branch + "\n");

    private static async Task<List<string>> OpenAsync(ShellTestContext test, params string[] names)
    {
        var paths = new List<string>();
        foreach (var name in names)
        {
            var path = Path.GetFullPath(await test.CreateFileAsync(name, Text));
            paths.Add(path);
            await test.Shell.OpenDocumentAsync(path);
        }
        return paths;
    }

    /// <summary>Closes the workspace with its tabs still open, which saves them as its tabs, closes them, and opens the workspace again.</summary>
    private static async Task ReopenWorkspaceAsync(ShellTestContext test, string workspace, Action? whileClosed = null)
    {
        test.Shell.Workspace = null;
        await test.Shell.Session.Saving;
        await CloseAllAsync(test);
        whileClosed?.Invoke();
        test.Shell.Workspace = Snapshot(workspace);
        await test.Shell.Session.Restoring;
    }

    private static async Task SwitchBranchAsync(ShellTestContext test, string branch)
    {
        await WriteHeadAsync(test, branch);
        await test.Shell.Session.CheckBranchAsync();
        await test.Shell.Session.Saving;
        Assert.Equal(branch, test.Shell.Session.Branch);
    }

    /// <summary>Stops watching the test's HEAD file before its folder is deleted.</summary>
    private static void CloseWorkspace(ShellTestContext test) => test.Shell.Workspace = null;

    private static async Task CloseAllAsync(ShellTestContext test)
    {
        foreach (var document in test.Shell.Documents.ToArray()) Assert.True(await test.Shell.CloseDocumentAsync(document));
        foreach (var image in test.Shell.Images.Items.ToArray()) test.Shell.CloseImage(image);
    }

    [Fact]
    public Task TabsComeBackInOrderWithTheActiveOneInFrontAndItsCaretWhereItWas() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        var paths = await OpenAsync(test, "A.cs", "B.cs", "C.cs", "D.cs");
        int offset = SessionPlanner.OffsetOf(Text, 4, 9);
        var b = shell.Documents[1];
        b.ReportCaret(4, 9, offset);
        shell.ActiveDocument = b;

        await ReopenWorkspaceAsync(test, workspace);

        Assert.Equal(["A.cs", "B.cs", "C.cs", "D.cs"], Names(test));
        var active = shell.ActiveDocument!;
        Assert.Equal(paths[1], active.State.Path);
        Assert.Equal((4, 9, offset), (active.State.CaretLine, active.State.CaretColumn, active.State.CaretOffset));
        Assert.Equal("Reopened 4 tabs", shell.Status);
    });

    [Fact]
    public Task ATableComesBackAsATableWithItsCaret() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        var path = Path.GetFullPath(await test.CreateFileAsync("people.csv", "Id,Name\n1,Ann\n2,Ben\n"));
        await shell.OpenDocumentAsync(path);
        shell.ActiveDocument!.ReportCaret(2, 3, 10);

        await ReopenWorkspaceAsync(test, workspace);

        var table = shell.ActiveDocument!;
        Assert.Equal((path, 10), (table.State.Path, table.State.CaretOffset));
        // Putting the caret back is not a request to see the text, so the file opens as the table it was.
        Assert.Equal(DocumentLayout.Preview, table.Preview!.Mode);
    });

    [Fact]
    public Task AFileOpenedWhileTheTabsComeBackStaysInFront() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs", "B.cs", "C.cs");
        shell.ActiveDocument = shell.Documents[1];
        var opened = Path.GetFullPath(await test.CreateFileAsync("D.cs", Text));
        shell.Workspace = null;
        await shell.Session.Saving;
        await CloseAllAsync(test);
        var state = await shell.DocumentSessions.PrefetchDocumentAsync(opened, CancellationToken.None);

        // The restore has started and waits for the disk when the file opens.
        shell.Workspace = Snapshot(workspace);
        shell.DocumentSessions.AddDocument(state!);
        Assert.False(shell.Session.Restoring.IsCompleted);
        await shell.Session.Restoring;

        Assert.Equal(opened, shell.ActiveDocument!.State.Path);
        Assert.Equal(["A.cs", "B.cs", "C.cs", "D.cs"], Names(test).Order());
        CloseWorkspace(test);
    });

    [Fact]
    public Task ImagesComeBackAmongTheOtherTabsWithTheOneThatWasInFront() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        var logo = await OpenImageAsync(test, "logo.png", width: 40);
        await OpenAsync(test, "B.cs");
        var icon = await OpenImageAsync(test, "icon.png");
        // Pinned, so first; and the other image is the tab in front.
        await shell.TogglePinTabCommand.ExecuteAsync(null);
        shell.Images.Active = shell.Images.Find(logo);
        Assert.Equal(["icon.png", "A.cs", "logo.png", "B.cs"], TabNames(test));

        await ReopenWorkspaceAsync(test, workspace);

        Assert.Equal(["icon.png", "A.cs", "logo.png", "B.cs"], TabNames(test));
        var front = Assert.IsType<ImageDocumentViewModel>(shell.ActiveTab);
        Assert.Equal(logo, front.FilePath);
        Assert.Null(shell.ActiveDocument);
        Assert.True(shell.Images.Find(icon)!.IsPinned);
        Assert.Equal("Reopened 4 tabs", shell.Status);
        // The tabs are back at once; each picture is read after its tab.
        for (int i = 0; i < 500 && front.Image is null; i++) await Task.Delay(10);
        Assert.Equal((40, ""), (front.Image!.PixelWidth, front.Error));

        // At start-up the files are open before the session is read, and the tab that was in front is put there all the same.
        shell.ActiveDocument = shell.Documents[0];
        await shell.Session.ReopenLastSessionCommand.ExecuteAsync(null);
        Assert.Same(front, shell.ActiveTab);
        Assert.Equal(["icon.png", "A.cs", "logo.png", "B.cs"], TabNames(test));
        CloseWorkspace(test);
    });

    [Fact]
    public Task ASolutionWithOnlyAnImageOpenBringsItBackUnlessItsFileIsGone() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        var logo = await OpenImageAsync(test, "logo.png");

        // Closing the solution closes its tabs with it, before the workspace changes, as a load of another solution does.
        Assert.True(await shell.DocumentSessions.CloseAllDocumentsForWorkspaceAsync());
        await shell.Session.Saving;
        shell.Workspace = null;
        await shell.Session.Saving;
        Assert.Empty(shell.OpenTabs);
        shell.Workspace = Snapshot(workspace);
        await shell.Session.Restoring;

        Assert.Equal(logo, Assert.Single(shell.OpenTabs).ContentId);
        Assert.Equal("Reopened 1 tab", shell.Status);

        await ReopenWorkspaceAsync(test, workspace, () => File.Delete(logo));
        Assert.Empty(shell.OpenTabs);
        Assert.Equal("No tabs reopened; 1 file no longer exists", shell.Status);
        Assert.Empty(test.Dialogs.Errors);
        CloseWorkspace(test);
    });

    [Fact]
    public Task ABranchsImagesAreItsTabsTooAndReopeningThemClosesTheOtherBranchsImage() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        await OpenWorkspaceAsync(test, branch: "main");
        await OpenAsync(test, "A.cs");
        var logo = await OpenImageAsync(test, "logo.png");

        await SwitchBranchAsync(test, "feature");
        Assert.False(shell.Session.HasOffer);
        shell.CloseImage(shell.Images.Find(logo)!);
        await OpenImageAsync(test, "icon.png");
        await shell.Session.SaveNowAsync();

        // Only an image tells the two branches' tabs apart, and that is enough to ask.
        await SwitchBranchAsync(test, "main");
        Assert.Equal("Switched to main. Reopen the 2 tabs you had here?", shell.Session.OfferText);
        Assert.Equal(["A.cs", "icon.png"], TabNames(test));

        await shell.Session.ReopenBranchTabsCommand.ExecuteAsync(null);

        Assert.False(shell.Session.HasOffer);
        Assert.Equal(["A.cs", "logo.png"], TabNames(test));
        Assert.Equal("Reopened 2 tabs", shell.Status);
        CloseWorkspace(test);
    });

    [Fact]
    public Task AnImageInFrontWhenWpfStudioClosesIsSavedAsTheTabInFront() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        var logo = await OpenImageAsync(test, "logo.png");
        await OpenAsync(test, "B.cs");
        shell.Images.Active = shell.Images.Find(logo);

        Assert.True(await shell.TryCloseAsync());

        var saved = await new SessionStore(Path.Combine(test.Root, "state")).LoadAsync(workspace, null);
        Assert.Equal(["A.cs", "logo.png", "B.cs"], saved!.Tabs.Select(tab => Path.GetFileName(tab.Path)));
        Assert.Equal(logo, Assert.Single(saved.Tabs, tab => tab.IsActive).Path);
    });

    [Fact]
    public Task AFileThatNoLongerExistsIsSkippedAndCounted() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var workspace = await OpenWorkspaceAsync(test);
        var paths = await OpenAsync(test, "A.cs", "B.cs", "C.cs");

        await ReopenWorkspaceAsync(test, workspace, () => File.Delete(paths[1]));

        Assert.Equal(["A.cs", "C.cs"], Names(test));
        Assert.Equal("Reopened 2 tabs; 1 file no longer exists", test.Shell.Status);
    });

    [Fact]
    public Task WithTheToggleOffNothingComesBackUntilAsked() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs", "B.cs");
        test.Shell.Session.ReopenTabsOnOpen = false;

        await ReopenWorkspaceAsync(test, workspace);
        Assert.Empty(test.Shell.Documents);

        await test.Shell.Session.ReopenLastSessionCommand.ExecuteAsync(null);
        Assert.Equal(["A.cs", "B.cs"], Names(test));
    });

    [Fact]
    public Task ASwitchToABranchWithOtherSavedTabsOffersThemAndReopenBringsThemBack() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        await OpenWorkspaceAsync(test, branch: "main");
        Assert.Equal("main", shell.Session.Branch);
        await OpenAsync(test, "A.cs", "B.cs");

        // A branch never seen before has nothing saved: nothing is asked, and the tabs stay.
        await SwitchBranchAsync(test, "feature");
        Assert.False(shell.Session.HasOffer);
        await CloseAllAsync(test);
        await OpenAsync(test, "C.cs");
        await shell.Session.SaveNowAsync();

        await SwitchBranchAsync(test, "main");
        Assert.True(shell.Session.HasOffer);
        Assert.Equal("Switched to main. Reopen the 2 tabs you had here?", shell.Session.OfferText);
        Assert.Equal(["C.cs"], Names(test));

        await shell.Session.ReopenBranchTabsCommand.ExecuteAsync(null);

        Assert.False(shell.Session.HasOffer);
        Assert.Equal(["A.cs", "B.cs"], Names(test));
        Assert.Equal("Reopened 2 tabs", shell.Status);
        CloseWorkspace(test);
    });

    [Fact]
    public Task KeepCurrentTabsLeavesTheTabsAsTheyAre() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        await OpenWorkspaceAsync(test, branch: "main");
        await OpenAsync(test, "A.cs");
        await SwitchBranchAsync(test, "feature");
        await CloseAllAsync(test);
        await OpenAsync(test, "C.cs");
        await shell.Session.SaveNowAsync();
        await SwitchBranchAsync(test, "main");
        Assert.True(shell.Session.HasOffer);

        shell.Session.KeepCurrentTabsCommand.Execute(null);

        Assert.False(shell.Session.HasOffer);
        Assert.Equal(["C.cs"], Names(test));
        CloseWorkspace(test);
    });

    [Fact]
    public Task NothingIsOfferedWhileATabHasUnsavedChanges() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        await OpenWorkspaceAsync(test, branch: "main");
        await OpenAsync(test, "A.cs");
        await SwitchBranchAsync(test, "feature");
        await CloseAllAsync(test);
        await OpenAsync(test, "C.cs");
        shell.ActiveDocument!.State.Content = "changed";
        Assert.True(shell.ActiveDocument.State.IsDirty);

        await SwitchBranchAsync(test, "main");

        Assert.False(shell.Session.HasOffer);
        Assert.Equal(["C.cs"], Names(test));
        CloseWorkspace(test);
    });

    [Fact]
    public Task ReopeningABranchsTabsNeverClosesATabWithUnsavedChanges() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        await OpenWorkspaceAsync(test, branch: "main");
        await OpenAsync(test, "A.cs", "B.cs");
        await SwitchBranchAsync(test, "feature");
        await CloseAllAsync(test);
        await OpenAsync(test, "C.cs", "D.cs");
        await shell.Session.SaveNowAsync();
        await SwitchBranchAsync(test, "main");
        Assert.True(shell.Session.HasOffer);
        // An edit made after the question was asked still keeps its tab open.
        var c = shell.Documents[0];
        c.State.Content = "changed";

        await shell.Session.ReopenBranchTabsCommand.ExecuteAsync(null);

        Assert.Contains(c, shell.Documents);
        Assert.True(c.State.IsDirty);
        Assert.Equal(["C.cs", "A.cs", "B.cs"], Names(test));
        CloseWorkspace(test);
    });

    [Fact]
    public Task ClosingTheWorkspaceWithoutAnsweringKeepsTheOfferedBranchTabs() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test, branch: "main");
        await OpenAsync(test, "A.cs", "B.cs");
        await SwitchBranchAsync(test, "feature");
        await CloseAllAsync(test);
        await OpenAsync(test, "C.cs");
        await shell.Session.SaveNowAsync();
        await SwitchBranchAsync(test, "main");
        Assert.True(shell.Session.HasOffer);

        // Closing the solution closes its tabs with it, before the workspace changes, as a load of another solution does.
        Assert.True(await shell.DocumentSessions.CloseAllDocumentsForWorkspaceAsync());
        await shell.Session.Saving;
        shell.Workspace = null;
        await shell.Session.Saving;
        shell.Workspace = Snapshot(workspace);
        await shell.Session.Restoring;

        Assert.Equal(["A.cs", "B.cs"], Names(test));
        CloseWorkspace(test);
    });

    [Fact]
    public Task AfterForgettingClosingTheSolutionDoesNotSaveTheSameTabsAgain() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        await shell.Session.SaveNowAsync();
        await shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);

        // Closing the solution closes its tabs with it, before the workspace changes.
        Assert.True(await shell.DocumentSessions.CloseAllDocumentsForWorkspaceAsync());
        await shell.Session.Saving;
        shell.Workspace = null;
        await shell.Session.Saving;
        shell.Workspace = Snapshot(workspace);
        await shell.Session.Restoring;

        Assert.Empty(shell.Documents);
    });

    [Fact]
    public Task AfterForgettingExitingDoesNotSaveTheSameTabsAgainButANewTabIsRemembered() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        await shell.Session.SaveNowAsync();
        await shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);
        var store = new SessionStore(Path.Combine(test.Root, "state"));

        // Nothing saved yet: the tabs open when they were forgotten are not written by a save.
        await shell.Session.SaveNowAsync();
        Assert.Null(await store.LoadAsync(workspace, null));

        Assert.True(await shell.TryCloseAsync());
        Assert.Null(await store.LoadAsync(workspace, null));
    });

    [Fact]
    public Task AfterForgettingOpeningATabRemembersTheTabsAgain() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        await shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);

        await OpenAsync(test, "B.cs");
        await shell.Session.SaveNowAsync();

        var saved = await new SessionStore(Path.Combine(test.Root, "state")).LoadAsync(workspace, null);
        Assert.Equal(["A.cs", "B.cs"], saved!.Tabs.Select(tab => Path.GetFileName(tab.Path)));
    });

    [Fact]
    public Task ForgettingTheSavedTabsLeavesNothingToReopen() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var workspace = await OpenWorkspaceAsync(test);
        await OpenAsync(test, "A.cs");
        await test.Shell.Session.SaveNowAsync();

        await test.Shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);
        await CloseAllAsync(test);
        test.Shell.Workspace = null;
        test.Shell.Workspace = Snapshot(workspace);
        await test.Shell.Session.Restoring;

        Assert.Empty(test.Shell.Documents);
    });
}

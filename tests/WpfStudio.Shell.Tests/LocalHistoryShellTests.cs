using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.History;

namespace WpfStudio.Shell.Tests;

public sealed class LocalHistoryShellTests
{
    private static async Task<string> OpenWorkspaceFileAsync(ShellTestContext test, string name, string content)
    {
        test.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(test.Root, "App.sln"), "test", [], []);
        var path = await test.CreateFileAsync(name, content);
        await test.Shell.OpenDocumentAsync(path);
        return path;
    }

    [Fact]
    public async Task OpeningAndSavingAFileKeepItsVersionsOutsideTheWorkspace()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "Customer.cs", "class Customer { }\n");
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "class Customer { int Id; }\n";
        await test.Shell.SaveCommand.ExecuteAsync(null);

        await test.Shell.History.ShowFileAsync(path);

        Assert.True(test.Shell.IsLocalHistoryOpen);
        Assert.Equal([LocalHistoryReason.Saved, LocalHistoryReason.Opened], test.Shell.History.Items.Select(item => item.Entry.Reason));
        Assert.Equal("+1 −1", LocalHistoryText.Lines(test.Shell.History.Items[0].Entry.Added, test.Shell.History.Items[0].Entry.Removed));
        // Kept under the data folder, never next to the source.
        Assert.StartsWith(Path.Combine(test.Root, "state", "history"), test.Shell.History.Folder, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Customer.cs"], Directory.EnumerateFiles(test.Root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task RestoringReplacesTheEditorTextInOneStepAndDoesNotSave()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "View.xaml.cs", "first\n");
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "second\n";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        editor.State.Content = "second, unsaved\n";

        await test.Shell.History.ShowFileAsync(path);
        test.Shell.History.SelectedItem = test.Shell.History.Items.Single(item => item.Entry.Reason == LocalHistoryReason.Opened);
        Assert.Equal("Restore this version", test.Shell.History.RestoreLabel);
        var version = editor.State.Version;
        await test.Shell.History.RestoreCommand.ExecuteAsync(null);

        Assert.Equal("first\n", editor.State.Content);
        Assert.Equal(version + 1, editor.State.Version);
        Assert.True(editor.State.IsDirty);
        Assert.Equal("second\n", await File.ReadAllTextAsync(path));
        Assert.False(test.Shell.IsLocalHistoryOpen);

        // The unsaved text the restore replaced is kept, so the restore itself can be undone from the history too.
        await test.Shell.History.ShowFileAsync(path);
        Assert.Equal(LocalHistoryReason.BeforeRestore, test.Shell.History.Items[0].Entry.Reason);
    }

    [Fact]
    public async Task DiscardedEditsAndDeletedFilesCanBeRestored()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "Old.cs", "class Old { }\n");
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "class Old { int Edited; }\n";
        Assert.True(await test.Shell.CloseDocumentAsync(editor, discardChanges: true));
        File.Delete(path);

        await test.Shell.History.ShowWorkspaceAsync();
        test.Shell.History.OnlyDeleted = true;
        var deleted = Assert.Single(test.Shell.History.Items);
        Assert.True(deleted.IsMissing);
        // Kept as discarded edits when the tab closed, and possibly once more as deleted, if the check ran after the delete.
        Assert.Contains(deleted.Entry.Reason, new[] { LocalHistoryReason.BeforeDiscard, LocalHistoryReason.Deleted });
        Assert.Equal("Restore file", test.Shell.History.RestoreLabel);

        await test.Shell.History.RestoreCommand.ExecuteAsync(null);

        Assert.Equal("class Old { int Edited; }\n", await File.ReadAllTextAsync(path));
        Assert.Equal(path, test.Shell.ActiveDocument?.State.Path);
    }

    [Fact]
    public async Task ADeletedFileComesBackWithItsByteOrderMark()
    {
        await using var test = new ShellTestContext();
        test.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(test.Root, "App.sln"), "test", [], []);
        var path = Path.Combine(test.Root, "Marked.cs");
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("class Marked { }\r\n")).ToArray();
        await File.WriteAllBytesAsync(path, original);
        await test.Shell.OpenDocumentAsync(path);
        Assert.True(await test.Shell.CloseDocumentAsync(test.Shell.ActiveDocument!));
        File.Delete(path);

        await test.Shell.History.ShowWorkspaceAsync();
        test.Shell.History.OnlyDeleted = true;
        Assert.Equal("Restore file", test.Shell.History.RestoreLabel);
        await test.Shell.History.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task EditsDiscardedOnExitAreWrittenBeforeTheShellHasClosed()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "Draft.cs", "class Draft { }\n");
        test.Shell.ActiveDocument!.State.Content = "class Draft { int Unsaved; }\n";
        test.Dialogs.SaveDecisions.Enqueue(SaveDecision.Discard);

        Assert.True(await test.Shell.TryCloseAsync());

        // Read straight from the folder, as the next session would: the process ends once the shell has closed, so
        // nothing may still be waiting in the queue.
        var store = new LocalHistoryStore(Path.Combine(test.Root, "state", "history"), test.Shell.Workspace!.Path);
        var discarded = Assert.Single(await store.EntriesForAsync(path), entry => entry.Reason == LocalHistoryReason.BeforeDiscard);
        Assert.Equal("class Draft { int Unsaved; }\n", await store.ReadTextAsync(discarded));
    }

    [Fact]
    public async Task ASaveKeepsTheTextItWroteEvenWhenTheEditorAndTheFileHaveMovedOn()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "Saved.cs", "first\n");
        var state = test.Shell.ActiveDocument!.State;
        state.Content = "written by the save\n";
        await test.Store.SaveAsync(state);
        // Before the shell hears of the save, the editor is edited again and another program rewrites the file.
        state.Content = "typed after the save\n";
        await File.WriteAllTextAsync(path, "written by another program\n");

        test.Shell.Messenger.Send(new DocumentSavedMessage(state));
        await test.Shell.History.ShowFileAsync(path);

        var store = new LocalHistoryStore(Path.Combine(test.Root, "state", "history"), test.Shell.Workspace!.Path);
        var saved = Assert.Single(await store.EntriesForAsync(path), entry => entry.Reason == LocalHistoryReason.Saved);
        Assert.Equal("written by the save\n", await store.ReadTextAsync(saved));
    }

    [Fact]
    public async Task OverwritingOutsideChangesKeepsThemFirst()
    {
        await using var test = new ShellTestContext();
        var path = await OpenWorkspaceFileAsync(test, "Shared.cs", "mine\n");
        var state = test.Shell.ActiveDocument!.State;
        // Another program writes, and the user overwrites it before the change banner has read the file.
        await File.WriteAllTextAsync(path, "written by another program\n");
        state.Content = "mine, edited\n";
        await test.Store.SaveAsync(state, overwriteExternal: true);
        await test.Shell.History.ShowFileAsync(path);

        var store = new LocalHistoryStore(Path.Combine(test.Root, "state", "history"), test.Shell.Workspace!.Path);
        // The change banner may also have kept it, if the file watcher was quicker than the save.
        var outside = (await store.EntriesForAsync(path)).Where(entry => entry.Reason == LocalHistoryReason.ChangedOnDisk).ToArray();
        Assert.NotEmpty(outside);
        foreach (var entry in outside) Assert.Equal("written by another program\n", await store.ReadTextAsync(entry));
        Assert.Equal("mine, edited\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task DiscardingAFileThatWasNeverSavedKeepsItsText()
    {
        await using var test = new ShellTestContext();
        test.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(test.Root, "App.sln"), "test", [], []);
        var path = Path.Combine(test.Root, "Draft.cs");
        var state = test.Store.Create(path, "class Draft { }\n");
        test.Shell.DocumentSessions.AddDocument(state);
        // An empty file that was never saved holds nothing worth keeping.
        var empty = test.Store.Create(Path.Combine(test.Root, "Empty.cs"));
        test.Shell.DocumentSessions.AddDocument(empty);

        Assert.True(await test.Shell.CloseDocumentAsync(test.Shell.Documents.Single(document => document.State == state), discardChanges: true));
        Assert.True(await test.Shell.CloseDocumentAsync(test.Shell.Documents.Single(document => document.State == empty), discardChanges: true));
        await test.Shell.History.ShowWorkspaceAsync();

        var discarded = Assert.Single(test.Shell.History.Items);
        Assert.Equal(LocalHistoryReason.BeforeDiscard, discarded.Entry.Reason);
        Assert.Equal("Draft.cs", discarded.Entry.Path);
        Assert.True(discarded.IsMissing);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task AShorterRetentionAsksBeforeItRemovesVersions()
    {
        await using var test = new ShellTestContext();
        await OpenWorkspaceFileAsync(test, "A.cs", "a\n");
        var history = test.Shell.History;
        await history.ShowWorkspaceAsync();
        // The last text of a file deleted twenty days ago, kept by an earlier session.
        var earlier = new LocalHistoryStore(Path.GetDirectoryName(history.Folder)!, test.Shell.Workspace!.Path, new FixedTime(DateTimeOffset.UtcNow.AddDays(-20)));
        await earlier.AddAsync(Path.Combine(test.Root, "Gone.cs"), "class Gone { }\n", LocalHistoryReason.Deleted);
        await history.ShowWorkspaceAsync();
        Assert.Equal(30, history.RetentionDays);
        var questions = new List<string>();
        test.Dialogs.WhileConfirming = title =>
        {
            questions.Add(title);
            return Task.CompletedTask;
        };

        // Declined: the period and every version stay.
        history.RetentionDays = 7;
        await history.RetentionChange;
        Assert.Equal(["Keep history for less time"], questions);
        Assert.Equal(30, history.RetentionDays);
        var store = new LocalHistoryStore(Path.Combine(test.Root, "state", "history"), test.Shell.Workspace.Path);
        await store.LoadSettingsAsync();
        Assert.Equal(30, store.Limits.RetentionDays);
        Assert.Equal(2, (await store.ReadAsync()).Entries.Count);

        // Accepted: the deleted file's version goes.
        test.Dialogs.Confirmations.Enqueue(true);
        history.RetentionDays = 7;
        await history.RetentionChange;
        await history.ShowWorkspaceAsync();
        Assert.Equal(7, history.RetentionDays);
        Assert.Equal(["A.cs"], (await store.ReadAsync()).Entries.Select(entry => entry.Path));

        // A longer period removes nothing, and nothing is asked.
        history.RetentionDays = 30;
        await history.RetentionChange;
        Assert.Equal(2, questions.Count);
    }

    [Fact]
    public async Task FilesGitIsAboutToDiscardAreKeptFirstAndAMissingOneDoesNotStopIt()
    {
        await using var test = new ShellTestContext();
        test.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(test.Root, "App.sln"), "test", [], []);
        var changed = await test.CreateFileAsync("Changed.cs", "class Changed { int Lost; }\n");
        var gone = Path.Combine(test.Root, "Gone.cs");

        // The shell sets the Git pane's hook; Git calls it with full paths before it overwrites or removes the files.
        var keep = Assert.IsType<Func<IReadOnlyList<string>, CancellationToken, Task>>(test.Shell.Features.Git.BeforeDiscard, exactMatch: false);
        await keep([changed, gone], CancellationToken.None);

        var store = new LocalHistoryStore(Path.Combine(test.Root, "state", "history"), test.Shell.Workspace!.Path);
        var kept = Assert.Single(await store.EntriesForAsync(changed));
        Assert.Equal(LocalHistoryReason.BeforeDiscard, kept.Reason);
        Assert.Equal("Before Git discard", kept.Label);
        Assert.Equal("class Changed { int Lost; }\n", await store.ReadTextAsync(kept));
        Assert.Empty(await store.EntriesForAsync(gone));
        // Opening the workspace started the Git pane's load of the folder, which is deleted when the test ends.
        await test.Shell.Features.Git.WhenLoadedAsync();
    }

    [Fact]
    public async Task ALabelKeepsUnsavedTextAndFiltersTheWorkspaceView()
    {
        await using var test = new ShellTestContext();
        await OpenWorkspaceFileAsync(test, "A.cs", "a\n");
        test.Shell.ActiveDocument!.State.Content = "a, unsaved\n";
        test.Dialogs.Prompts.Enqueue("before the new layout");

        await test.Shell.History.PutLabelCommand.ExecuteAsync(null);
        await test.Shell.History.ShowWorkspaceAsync();

        var label = Assert.Single(test.Shell.History.Items, item => item.HasLabel);
        Assert.Equal("before the new layout", label.Label);
        Assert.Equal(2, test.Shell.History.SinceChoices.Count);
        test.Shell.History.Since = test.Shell.History.SinceChoices[1];
        Assert.Empty(test.Shell.History.Items);
    }
}

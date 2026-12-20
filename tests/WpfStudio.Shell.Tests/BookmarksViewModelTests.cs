using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Bookmarks: toggling, stepping through them in order, following edits, keeping them per workspace, and their marks in the editor.</summary>
public sealed class BookmarksViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-bookmarks-" + Guid.NewGuid().ToString("N"));

    public BookmarksViewModelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private string File(string name, string text = "one\ntwo\nthree\nfour\n")
    {
        var path = Path.Combine(_root, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task TogglingAddsAndRemovesAndNextGoesRoundInFileOrder()
    {
        var (a, b) = (File("A.cs"), File("B.cs"));
        var host = new Host(_root);
        using var bookmarks = new BookmarksViewModel(host, new WorkspaceStateStore<BookmarkItem>("bookmarks", _root), new WeakReferenceMessenger());
        await bookmarks.LoadAsync();
        var changed = new List<string>();
        bookmarks.Changed += changed.Add;

        Assert.True(bookmarks.Toggle(b, 2, "  two "));
        Assert.True(bookmarks.Toggle(a, 3, "three"));
        Assert.True(bookmarks.Toggle(a, 1, "one"));
        Assert.Equal([(a, 1), (a, 3), (b, 2)], bookmarks.Items.Select(item => (item.Path, item.Line)));
        Assert.Equal("two", bookmarks.Items[2].LineText);
        Assert.Equal([1, 3], bookmarks.LinesFor(a));
        Assert.Equal([b, a, a], changed);

        Assert.Equal((a, 3), Place(bookmarks.Next((a, 1), forward: true)));
        Assert.Equal((a, 3), Place(bookmarks.Next((a, 2), forward: true)));
        Assert.Equal((a, 1), Place(bookmarks.Next((b, 2), forward: true)));
        Assert.Equal((b, 2), Place(bookmarks.Next((a, 1), forward: false)));
        Assert.Equal((a, 1), Place(bookmarks.Next(null, forward: true)));

        Assert.False(bookmarks.Toggle(a, 3, "three"));
        Assert.Equal([1], bookmarks.LinesFor(a));
        await bookmarks.GoToAsync(bookmarks.Items[0]);
        Assert.Equal([(a, 1, 1)], host.Navigations);
    }

    [Fact]
    public async Task BookmarksFollowEditsAndTwoThatMeetBecomeOne()
    {
        var path = File("A.cs");
        using var bookmarks = new BookmarksViewModel(new Host(_root), new WorkspaceStateStore<BookmarkItem>("bookmarks", _root), new WeakReferenceMessenger());
        await bookmarks.LoadAsync();
        bookmarks.Toggle(path, 3, "three");
        bookmarks.Toggle(path, 4, "four");
        bookmarks.Follow(path, "one\ntwo\nthree\nfour\n", "zero\none\ntwo\nthree\nfour\n");
        Assert.Equal([4, 5], bookmarks.LinesFor(path));
        Assert.Equal("three", bookmarks.Items[0].LineText);
        // Removing the line of one bookmark puts it where the next one is: one stays.
        bookmarks.Follow(path, "zero\none\ntwo\nthree\nfour\n", "zero\none\ntwo\nfour\n");
        Assert.Equal([4], bookmarks.LinesFor(path));
        Assert.Equal("four", Assert.Single(bookmarks.Items).LineText);
    }

    [Fact]
    public async Task BookmarksAreSavedForTheWorkspaceAndThoseOfDeletedFilesDropQuietly()
    {
        var (kept, deleted) = (File("Kept.cs"), File("Deleted.cs"));
        var store = new WorkspaceStateStore<BookmarkItem>("bookmarks", _root);
        using (var first = new BookmarksViewModel(new Host(_root), store, new WeakReferenceMessenger()))
        {
            await first.LoadAsync();
            first.Toggle(kept, 2, "two");
            first.Toggle(deleted, 1, "one");
            first.Find(kept, 2)!.Label = "Remember this";
            // Saving waits for a pause in changes, and closing drops a save that has not been written. How long the pause and
            // the write take is the machine's business, so wait for the file itself.
            var workspace = Path.Combine(_root, "App.sln");
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!((await store.LoadAsync(workspace)) is { Count: 2 } saved && saved.Any(item => item.Label == "Remember this")) && DateTime.UtcNow < deadline)
                await Task.Delay(50);
        }
        System.IO.File.Delete(deleted);
        using var second = new BookmarksViewModel(new Host(_root), store, new WeakReferenceMessenger());
        await second.LoadAsync();
        var bookmark = Assert.Single(second.Items);
        Assert.Equal((kept, 2, "Remember this"), (bookmark.Path, bookmark.Line, bookmark.Label));
        await UntilAsync(() => bookmark.LineText == "two");
    }

    [Fact]
    public Task TheEditorMarksBookmarkedLines() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(_root, "Marks.txt"), "one\ntwo\nthree\n");
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { }) { Preferences = new EditorPreferences(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        int raised = 0;
        editor.MarkersChanged += () => raised++;
        model.BookmarkLines = [2, 40];
        Assert.Equal(1, raised);
        var mark = Assert.Single(editor.Marks());
        Assert.Equal(new EditorMark(EditorMarkKind.Bookmark, 2, 2, 4, "Bookmark, line 2: two"), mark);
    });

    private static (string, int)? Place(BookmarkEntry? entry) => entry is null ? null : (entry.Path, entry.Line);

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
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
        return completion.Task;
    }

    private sealed class Host(string root) : IWorkbenchHost
    {
        public List<(string Path, int Line, int Column)> Navigations { get; } = [];
        public string? WorkspacePath => Path.Combine(root, "App.sln");
        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [];

        public event Action? DocumentsChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) { }

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigations.Add((path, line, column));
            return Task.CompletedTask;
        }

        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
